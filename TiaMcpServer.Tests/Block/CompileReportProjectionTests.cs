using System.Reflection;
using Siemens.Engineering;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.OpennessWorker.Openness.Block;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class CompileReportProjectionTests
{
    [Fact]
    public void CompileCheckFlattenNotesRemoval()
    {
        // Catches: compile_check rows keeping a local path, or removing it without the omission note.
        var projection = Flatten(
            new[] { new Message(@"Cannot open C:\temp\x.xml", @"\\host\share", "Error") }
        );

        var row = Assert.Single(projection.Messages);
        Assert.Equal("Cannot open [removed]", row.Description);
        Assert.Equal("[removed]", row.Path);
        Assert.True(projection.WasTruncated);
    }

    [Fact]
    public void Flatten_PreservesTopLevelFields()
    {
        // Catches field loss at the extracted projection seam independently of Siemens access.
        var projection = Flatten(new[] { new Message("Missing tag", "PLC/Blocks/Main", "Error") });

        var row = Assert.Single(projection.Messages);
        Assert.Equal("Missing tag", row.Description);
        Assert.Equal("PLC/Blocks/Main", row.Path);
        Assert.Equal("Error", row.Severity);
        Assert.False(projection.WasTruncated);
    }

    [Fact]
    public void Flatten_VisitsBlankParentBeforeNestedErrorAndWarning()
    {
        var root = new Message("", "PLC/Blocks", "Information");
        var error = new Message("Missing tag", "PLC/Blocks/Main", "Error");
        error.Children.Add(new Message("Conversion", "PLC/Blocks/Helper", "Warning"));
        root.Children.Add(error);

        var projection = Flatten(new[] { root });

        Assert.Equal(
            new[] { "", "Missing tag", "Conversion" },
            projection.Messages.Select(m => m.Description)
        );
        Assert.Equal(
            new[] { "Information", "Error", "Warning" },
            projection.Messages.Select(m => m.Severity)
        );
        Assert.Equal(
            new[] { "PLC/Blocks", "PLC/Blocks/Main", "PLC/Blocks/Helper" },
            projection.Messages.Select(m => m.Path)
        );
        Assert.False(projection.WasTruncated);
    }

    [Theory]
    [InlineData(16, 16, false)]
    [InlineData(17, 16, true)]
    public void Flatten_BoundsDepth(int depth, int expectedRows, bool truncated)
    {
        var root = new Message("1", "", "Information");
        var current = root;
        for (var level = 2; level <= depth; level++)
        {
            var child = new Message(level.ToString(), "", "Information");
            current.Children.Add(child);
            current = child;
        }

        var projection = Flatten(new[] { root });

        Assert.Equal(expectedRows, projection.Messages.Count);
        Assert.Equal("16", projection.Messages.Last().Description);
        Assert.Equal(truncated, projection.WasTruncated);
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(201, true)]
    public void Flatten_BoundsWideMessageTrees(int count, bool truncated)
    {
        var projection = Flatten(
            Enumerable.Range(0, count).Select(i => new Message(i.ToString(), "", "Information"))
        );

        Assert.Equal(200, projection.Messages.Count);
        Assert.Equal("199", projection.Messages.Last().Description);
        Assert.Equal(truncated, projection.WasTruncated);
    }

    [Theory]
    [InlineData(1024, false)]
    [InlineData(1025, true)]
    public void Flatten_BoundsEachField(int length, bool truncated)
    {
        var projection = Flatten(
            new[] { new Message(new string('d', length), new string('p', length), "Error") }
        );

        var row = Assert.Single(projection.Messages);
        Assert.Equal(new string('d', 1024), row.Description);
        Assert.Equal(new string('p', 1024), row.Path);
        Assert.Equal(truncated, projection.WasTruncated);
    }

    [Fact]
    public void Flatten_SharesCharacterBudgetAcrossPlcs()
    {
        var budget = new CompileReportProjection.Budget();
        var roots = Enumerable
            .Range(0, 20)
            .Select(_ => new Message(new string('d', 1000), "", "Error"));

        var first = Flatten(roots, budget);
        var second = Flatten(roots, budget);

        Assert.Equal(20, first.Messages.Count);
        Assert.Equal(12, second.Messages.Count);
        Assert.False(first.WasTruncated);
        Assert.True(second.WasTruncated);
        Assert.Equal(
            32000,
            first.Messages.Concat(second.Messages).Sum(m => m.Description.Length + m.Path.Length)
        );
    }

    [Fact]
    public void Flatten_SharesMessageBudgetAcrossPlcs()
    {
        var budget = new CompileReportProjection.Budget();
        var roots = Enumerable.Range(0, 150).Select(_ => new Message("d", "p", "Error"));

        var first = Flatten(roots, budget);
        var second = Flatten(roots, budget);

        Assert.Equal(150, first.Messages.Count);
        Assert.Equal(50, second.Messages.Count);
        Assert.False(first.WasTruncated);
        Assert.True(second.WasTruncated);
    }

    [Fact]
    public void Flatten_SanitizesFailedPropertyReadAndRetainsChildren()
    {
        var parent = new Message("parent", "", "Information");
        parent.Children.Add(new Message("child", "child-path", "Error"));

        var projection = CompileReportProjection.Flatten(
            new[] { parent },
            m => m.Description,
            m => m == parent ? throw new InvalidOperationException("private-path-secret") : m.Path,
            m => m.Severity,
            m => m.Children,
            new CompileReportProjection.Budget(),
            owner: null,
            observation: false
        );

        Assert.True(projection.WasTruncated);
        Assert.Equal(new[] { "parent", "child" }, projection.Messages.Select(m => m.Description));
        Assert.Equal(new[] { "", "child-path" }, projection.Messages.Select(m => m.Path));
    }

    [Fact]
    public void Flatten_TruncationDoesNotSplitSurrogatePairs()
    {
        var projection = Flatten(
            new[] { new Message(new string('d', 1023) + "\U0001F600", "", "Error") }
        );

        var row = Assert.Single(projection.Messages);
        Assert.Equal(new string('d', 1023), row.Description);
        Assert.True(projection.WasTruncated);
    }

    [Fact]
    public void Flatten_StopsAfterTheBudgetWithoutEnumeratingTheWholeSource()
    {
        var readCount = 0;
        IEnumerable<Message> Messages()
        {
            while (readCount < 1000)
            {
                readCount++;
                yield return new Message("d", "p", "Information");
            }
        }

        var projection = Flatten(Messages());

        Assert.Equal(200, projection.Messages.Count);
        Assert.Equal(201, readCount);
        Assert.True(projection.WasTruncated);
    }

    [Fact]
    public void Flatten_PreservesRowsWhenEnumerationFails()
    {
        IEnumerable<Message> Messages()
        {
            yield return new Message("retained", "path", "Error");
            throw new InvalidOperationException("private-project-path");
        }

        var projection = Flatten(Messages());

        Assert.Equal("retained", Assert.Single(projection.Messages).Description);
        Assert.True(projection.WasTruncated);
    }

    [Fact]
    public void Flatten_EmptyPlcAfterBudgetExhaustionIsNotMarkedTruncated()
    {
        var budget = new CompileReportProjection.Budget();
        Flatten(Enumerable.Range(0, 200).Select(_ => new Message("d", "p", "Information")), budget);

        var projection = Flatten(Array.Empty<Message>(), budget);

        Assert.Empty(projection.Messages);
        Assert.False(projection.WasTruncated);
    }

    public static IEnumerable<object[]> NestedFailureStages()
    {
        foreach (var stage in new[] { "description", "path", "severity", "children", "move-next" })
        foreach (var wrapped in new[] { false, true })
            yield return new object[] { stage, wrapped };
    }

    public static IEnumerable<object[]> NestedInfrastructureFailures()
    {
        foreach (var stage in NestedFailureStages())
        foreach (
            var kind in new[] { "session", "io", "cancel", "format", "derived-invalid-operation" }
        )
            yield return new[] { stage[0], stage[1], kind };
    }

    [Theory]
    [MemberData(nameof(NestedFailureStages))]
    public void Flatten_NestedExpectedFailureRetainsBoundedSanitizedDiagnostics(
        string stage,
        bool wrapped
    )
    {
        var failure = Wrap(new InvalidOperationException("private-project-path-secret"), wrapped);

        var projection = ProjectWithNestedFailure(stage, failure);

        Assert.True(projection.WasTruncated);
        Assert.Equal("parent", projection.Messages[0].Description);
        Assert.Equal(stage == "children" ? 2 : 3, projection.Messages.Count);
        var child = projection.Messages[1];
        Assert.Equal(stage == "description" ? "" : "child", child.Description);
        Assert.Equal(stage == "path" ? "" : "child-path", child.Path);
        Assert.Equal(stage == "severity" ? "Information" : "Error", child.Severity);
        if (stage != "children")
            Assert.Equal("grandchild", projection.Messages[2].Description);
        var json = System.Text.Json.JsonSerializer.Serialize(projection.Messages);
        Assert.DoesNotContain("private-project-path-secret", json);
        Assert.True(json.Length < 60000);
    }

    [Theory]
    [MemberData(nameof(NestedInfrastructureFailures))]
    public void Flatten_NestedInfrastructureFailurePropagates(
        string stage,
        bool wrapped,
        string kind
    )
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

        var propagated = Assert.ThrowsAny<Exception>(() =>
            ProjectWithNestedFailure(stage, Wrap(failure, wrapped))
        );

        // The generic seam may preserve the reflection wrapper or unwrap it; neither may
        // turn the underlying infrastructure/interruption failure into partial success.
        if (propagated is TargetInvocationException reflectionFailure)
            propagated = reflectionFailure.InnerException!;
        Assert.Same(failure, propagated);
    }

    private static Exception Wrap(Exception failure, bool wrapped) =>
        wrapped ? new TargetInvocationException(failure) : failure;

    private static CompileReportProjection.Projection ProjectWithNestedFailure(
        string stage,
        Exception failure
    )
    {
        var parent = new Message("parent", "parent-path", "Information");
        var child = new Message("child", "child-path", "Error");
        child.Children.Add(new Message("grandchild", "grandchild-path", "Warning"));
        parent.Children.Add(child);

        IEnumerable<Message> ChildrenThenFailure()
        {
            foreach (var message in child.Children)
                yield return message;
            // This is thrown by MoveNext only after real nested diagnostics were retained.
            throw failure;
        }

        return CompileReportProjection.Flatten(
            new[] { parent },
            m =>
                ReferenceEquals(m, child) && stage == "description" ? throw failure : m.Description,
            m => ReferenceEquals(m, child) && stage == "path" ? throw failure : m.Path,
            m => ReferenceEquals(m, child) && stage == "severity" ? throw failure : m.Severity,
            m =>
                ReferenceEquals(m, child)
                    ? stage == "children"
                        ? throw failure
                        : stage == "move-next"
                            ? ChildrenThenFailure()
                            : m.Children
                    : m.Children,
            new CompileReportProjection.Budget(),
            owner: null,
            observation: false
        );
    }

    private sealed class UnexpectedInvalidOperationException : InvalidOperationException { }

    // ---- Observation walk (import outcomes) ----

    private static readonly CompileOwner MainOwner = new CompileOwner(
        "PLC_1",
        new[] { "Group", "Sub" },
        "Main",
        CompileOwnerKind.Block
    );

    private static Message Node(
        string path,
        string description = "",
        string severity = "Information",
        params Message[] children
    )
    {
        var node = new Message(description, path, severity);
        node.Children.AddRange(children);
        return node;
    }

    private static Message Summary() =>
        new Message("Compiling finished (errors: 2; warnings: 1)", null!, "Information");

    private static Message[] Tree(params Message[] objects) =>
        new[]
        {
            Node("PLC_1", "", "Error", Node("Program blocks", "", "Error", objects)),
            Summary(),
        };

    private static Message Groups(Message leaf, params string[] groups)
    {
        var node = leaf;
        for (var i = groups.Length - 1; i >= 0; i--)
            node = Node(groups[i], "", node.Severity, node);
        return node;
    }

    [Fact]
    public void ObservationTagsTargetSubtreeIncludingObjectNode()
    {
        // Catches: the object node's own message, or its children, not attributed to the target.
        var roots = Tree(
            Groups(
                Node(
                    "Main (FC1)",
                    "Main has errors.",
                    "Error",
                    Node("Network 1", "Expression expected.", "Error")
                ),
                "Group",
                "Sub"
            )
        );

        var projection = Observe(roots, MainOwner);

        var main = projection.Messages.Single(m => m.Description == "Main has errors.");
        var network = projection.Messages.Single(m => m.Description == "Expression expected.");
        Assert.Equal("target", main.Owner);
        Assert.Equal("target", network.Owner);
        Assert.Equal(2, projection.TargetErrorCount);
        Assert.Equal(0, projection.OtherErrorCount);
    }

    [Fact]
    public void ObservationRequiresExactGroupChain()
    {
        // Catches: matching by name alone, attributing a same-named object in another group.
        var roots = Tree(
            Groups(
                Node("Main (FC1)", "", "Error", Node("Network 1", "Target error.", "Error")),
                "Group",
                "Sub"
            ),
            Groups(
                Node("Main (FC7)", "", "Error", Node("Network 2", "Foreign error.", "Error")),
                "Group"
            ),
            Groups(
                Node("Main (FC8)", "", "Error", Node("Network 3", "Cased error.", "Error")),
                "group",
                "sub"
            )
        );

        var projection = Observe(roots, MainOwner);

        Assert.Equal("target", Row(projection, "Target error.").Owner);
        Assert.Equal("other", Row(projection, "Foreign error.").Owner);
        Assert.Equal("other", Row(projection, "Cased error.").Owner);
        Assert.Equal(1, projection.TargetErrorCount);
        Assert.Equal(2, projection.OtherErrorCount);
    }

    [Fact]
    public void ObservationIgnoresCategoryText()
    {
        // Catches: matching the UI-language category label at depth 2.
        var roots = new[]
        {
            Node(
                "PLC_1",
                "",
                "Error",
                Node(
                    "Programmbausteine",
                    "",
                    "Error",
                    Groups(
                        Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error")),
                        "Group",
                        "Sub"
                    )
                )
            ),
        };

        var projection = Observe(roots, MainOwner);

        Assert.Equal("target", Row(projection, "e").Owner);
    }

    [Fact]
    public void ObservationSplitsBlocksFromTypes()
    {
        // Catches: a UDT named like the block (or vice versa) being taken as the target.
        var roots = Tree(
            Groups(
                Node("Main (UDT)", "", "Error", Node("Interface", "Type error.", "Error")),
                "Group",
                "Sub"
            ),
            Groups(
                Node("Main (FB2)", "", "Error", Node("Network 1", "Block error.", "Error")),
                "Group",
                "Sub"
            )
        );

        var block = Observe(roots, MainOwner);
        var type = Observe(
            roots,
            new CompileOwner("PLC_1", new[] { "Group", "Sub" }, "Main", CompileOwnerKind.Type)
        );

        Assert.Equal("other", Row(block, "Type error.").Owner);
        Assert.Equal("target", Row(block, "Block error.").Owner);
        Assert.Equal("target", Row(type, "Type error.").Owner);
        Assert.Equal("other", Row(type, "Block error.").Owner);
    }

    [Fact]
    public void ObservationTagsRepeatedObjectNodes()
    {
        var roots = Tree(
            Groups(
                Node("Main (FC1)", "", "Error", Node("Network 1", "first", "Error")),
                "Group",
                "Sub"
            ),
            Groups(
                Node("Main (FC1)", "", "Warning", Node("Network 4", "second", "Warning")),
                "Group",
                "Sub"
            )
        );

        var projection = Observe(roots, MainOwner);

        Assert.Equal("target", Row(projection, "first").Owner);
        Assert.Equal("target", Row(projection, "second").Owner);
    }

    [Fact]
    public void ObservationBuildsObjectWithGroupChain()
    {
        // Catches: object labels missing their group chain, or carrying the PLC/category labels.
        var roots = Tree(
            Groups(
                Node("Helper (FB2)", "", "Error", Node("Network 1", "e", "Error")),
                "Group",
                "Sub"
            ),
            Node("Data (DB3)", "", "Error", Node("Interface", "f", "Error"))
        );

        var projection = Observe(roots, MainOwner);

        Assert.Equal("Group/Sub/Helper (FB2)", Row(projection, "e").Object);
        Assert.Equal("Data (DB3)", Row(projection, "f").Object);
    }

    [Fact]
    public void SummaryRowHasNoObject()
    {
        // Catches: the depth-1 summary row counted as an other-object error.
        var roots = Tree(
            Groups(Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error")), "Group", "Sub")
        );
        roots[1] = new Message("Compiling finished (errors: 1)", null!, "Error");

        var projection = Observe(roots, MainOwner);

        var summary = Row(projection, "Compiling finished (errors: 1)");
        Assert.Null(summary.Object);
        Assert.Equal("other", summary.Owner);
        Assert.Equal(0, projection.OtherErrorCount);
    }

    [Fact]
    public void ObservationDropsContainersButWalksChildren()
    {
        // Catches: empty-description containers kept (wasting the message budget) or their
        // children skipped.
        var roots = Tree(
            Groups(Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error")), "Group", "Sub")
        );

        var projection = Observe(roots, MainOwner);

        Assert.DoesNotContain(projection.Messages, m => m.Description.Length == 0);
        Assert.Equal(
            new[] { "e", "Compiling finished (errors: 2; warnings: 1)" },
            projection.Messages.Select(m => m.Description)
        );
    }

    [Fact]
    public void ObservationRanksTargetErrorsFirst()
    {
        // Catches: least important rows surviving trailing removal ahead of the target's errors.
        var roots = Tree(
            Groups(
                Node(
                    "Other (FC2)",
                    "",
                    "Error",
                    Node("Network 1", "other info", "Information"),
                    Node("Network 2", "other error", "Error")
                ),
                "Group",
                "Sub"
            ),
            Groups(
                Node(
                    "Main (FC1)",
                    "",
                    "Error",
                    Node("Network 1", "target info", "Information"),
                    Node("Network 2", "target warning", "Warning"),
                    Node("Network 3", "target error", "Error")
                ),
                "Group",
                "Sub"
            )
        );

        var located = Observe(roots, MainOwner);
        var notLocated = Observe(
            roots,
            new CompileOwner("PLC_1", new[] { "Group", "Sub" }, "Absent", CompileOwnerKind.Block)
        );

        Assert.Equal(
            new[]
            {
                "target warning",
                "target error",
                "other error",
                "target info",
                "other info",
                "Compiling finished (errors: 2; warnings: 1)",
            },
            located.Messages.Select(m => m.Description)
        );
        Assert.Equal(
            new[]
            {
                "other error",
                "target warning",
                "target error",
                "other info",
                "target info",
                "Compiling finished (errors: 2; warnings: 1)",
            },
            notLocated.Messages.Select(m => m.Description)
        );
    }

    [Fact]
    public void ObservationLeavesRowsUntaggedWhenTargetNotFound()
    {
        // Catches: claiming `other` for every row when the target's node shape was not recognized.
        var roots = Tree(
            Groups(Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error")), "Group", "Sub")
        );

        var otherPlc = Observe(
            roots,
            new CompileOwner("PLC_2", new[] { "Group", "Sub" }, "Main", CompileOwnerKind.Block)
        );
        var noOwner = Observe(roots, null);

        foreach (var projection in new[] { otherPlc, noOwner })
        {
            Assert.All(projection.Messages, m => Assert.Null(m.Owner));
            Assert.Null(projection.TargetErrorCount);
            Assert.Null(projection.OtherErrorCount);
            Assert.Equal("Group/Sub/Main (FC1)", Row(projection, "e").Object);
        }
    }

    [Fact]
    public void ObservationNullsCountsWhenTruncated()
    {
        // Catches: counts presented as complete when rows were lost to a limit.
        var networks = Enumerable
            .Range(0, 250)
            .Select(i => Node($"Network {i}", "e" + i, "Error"))
            .ToArray();
        var roots = Tree(Groups(Node("Main (FC1)", "", "Error", networks), "Group", "Sub"));

        var projection = Observe(roots, MainOwner);

        Assert.True(projection.WasTruncated);
        Assert.Equal("target", projection.Messages[0].Owner);
        Assert.Null(projection.TargetErrorCount);
        Assert.Null(projection.OtherErrorCount);
    }

    [Theory]
    [InlineData("description")]
    [InlineData("path")]
    [InlineData("severity")]
    [InlineData("children")]
    public void ObservationNullsCountsWhenARowDetailIsUnreadable(string detail)
    {
        // Catches: a row of unknown severity (or a lost row) missing from counts shown as exact.
        var unreadable = Node("Network 2", "unreadable", "Error");
        var roots = Tree(
            Groups(
                Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error"), unreadable),
                "Group",
                "Sub"
            )
        );
        T Read<T>(Message message, string name, T value) =>
            ReferenceEquals(message, unreadable) && name == detail
                ? throw new InvalidOperationException("private-project-path")
                : value;

        var projection = CompileReportProjection.Flatten(
            roots,
            m => Read(m, "description", m.Description),
            m => Read(m, "path", m.Path),
            m => Read(m, "severity", m.Severity),
            m => Read(m, "children", m.Children),
            new CompileReportProjection.Budget(),
            MainOwner,
            observation: true
        );

        // The target is located, so only the unreadable detail can withhold the counts.
        Assert.Equal("target", Row(projection, "e").Owner);
        Assert.Null(projection.TargetErrorCount);
        Assert.Null(projection.OtherErrorCount);
        Assert.True(projection.WasTruncated);
    }

    [Fact]
    public void ObservationKeepsCountsWhenOnlyTextWasSanitized()
    {
        var roots = Tree(
            Groups(
                Node(
                    "Main (FC1)",
                    "",
                    "Error",
                    Node("Network 1", @"Cannot open C:\x\y.xml", "Error")
                ),
                "Group",
                "Sub"
            )
        );

        var projection = Observe(roots, MainOwner);

        Assert.True(projection.WasTruncated);
        Assert.Equal(1, projection.TargetErrorCount);
    }

    [Fact]
    public void ObservationAcceptsNullAndEmptyPaths()
    {
        // Catches: a null/empty path label crashing the walk or breaking the label stack.
        var roots = new[]
        {
            Node(
                "PLC_1",
                "",
                "Error",
                Node(
                    "Program blocks",
                    "",
                    "Error",
                    Groups(
                        Node(
                            "Main (FC1)",
                            "",
                            "Error",
                            Node(null!, "null path", "Error"),
                            Node("", "empty path", "Error")
                        ),
                        "Group",
                        "Sub"
                    )
                )
            ),
            Node(null!, "", "Information", Node("", "Safety note", "Warning")),
        };

        var projection = Observe(roots, MainOwner);

        Assert.Equal("target", Row(projection, "null path").Owner);
        Assert.Equal("target", Row(projection, "empty path").Owner);
        Assert.Equal("other", Row(projection, "Safety note").Owner);
        Assert.Null(Row(projection, "Safety note").Object);
        Assert.Equal(2, projection.TargetErrorCount);
    }

    [Fact]
    public void CompileCheckRowsUnchanged()
    {
        // Catches: observation behavior leaking into compile_check rows.
        var roots = Tree(
            Groups(Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error")), "Group", "Sub")
        );

        var projection = CompileReportProjection.Flatten(
            roots,
            m => m.Description,
            m => m.Path,
            m => m.Severity,
            m => m.Children,
            new CompileReportProjection.Budget(),
            MainOwner,
            observation: false
        );

        Assert.Equal(
            new[] { "PLC_1", "Program blocks", "Group", "Sub", "Main (FC1)", "Network 1", "" },
            projection.Messages.Select(m => m.Path)
        );
        Assert.All(projection.Messages, m => Assert.Null(m.Owner));
        Assert.All(projection.Messages, m => Assert.Null(m.Object));
        Assert.Null(projection.TargetErrorCount);
        Assert.Null(projection.OtherErrorCount);
    }

    private static CompileMessageInfo Row(
        CompileReportProjection.Projection projection,
        string description
    ) => projection.Messages.Single(m => m.Description == description);

    [Fact]
    public void ObservationAcceptsDeviceFrameAbovePlc()
    {
        // Catches: a PC-based controller whose report adds the device node above the PLC node
        // (observed live) leaving the target unlocated and the category inside `object`.
        var roots = new[]
        {
            Node(
                "IPC_1",
                "",
                "Error",
                Tree(
                    Groups(
                        Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error")),
                        "Group",
                        "Sub"
                    ),
                    Node("Helper (FB2)", "", "Error", Node("Network 1", "f", "Error"))
                )[0]
            ),
            Summary(),
        };

        var projection = Observe(roots, MainOwner, plcName: "PLC_1", deviceName: "IPC_1");

        Assert.Equal("target", Row(projection, "e").Owner);
        Assert.Equal("Group/Sub/Main (FC1)", Row(projection, "e").Object);
        Assert.Equal("other", Row(projection, "f").Owner);
        Assert.Equal("Helper (FB2)", Row(projection, "f").Object);
        Assert.Equal(1, projection.TargetErrorCount);
        Assert.Equal(1, projection.OtherErrorCount);
    }

    [Fact]
    public void ObservationKeepsPlcRootWhenDeviceSharesPlcName()
    {
        // Catches: a device named like its PLC shifting the frame of a PLC-rooted tree.
        var roots = Tree(
            Groups(Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error")), "Group", "Sub")
        );

        var projection = Observe(roots, MainOwner, plcName: "PLC_1", deviceName: "PLC_1");

        Assert.Equal("target", Row(projection, "e").Owner);
        Assert.Equal("Group/Sub/Main (FC1)", Row(projection, "e").Object);
    }

    [Fact]
    public void ObservationLeavesUnknownFrameUntagged()
    {
        // Catches: guessing a frame for a depth-1 node that is not the compiled device.
        var roots = new[]
        {
            Node(
                "Something",
                "",
                "Error",
                Tree(
                    Groups(
                        Node("Main (FC1)", "", "Error", Node("Network 1", "e", "Error")),
                        "Group",
                        "Sub"
                    )
                )[0]
            ),
        };

        var projection = Observe(roots, MainOwner, plcName: "PLC_1", deviceName: "IPC_1");

        Assert.Null(Row(projection, "e").Owner);
        Assert.Null(projection.TargetErrorCount);
    }

    [Fact]
    public void BoundSerializedReport_DropsTheLastRowsFirst()
    {
        // Catches: trimming from the front, which would drop the target errors ranked first.
        // '<' is escaped to six characters, so only the serialized size exceeds the limit.
        static PlcCompileInfo Plc(string name, int rows)
        {
            var plc = new PlcCompileInfo { PlcName = name, State = "Error" };
            for (var index = 0; index < rows; index++)
                plc.Messages.Add(
                    new CompileMessageInfo
                    {
                        Description = $"{name}-{index:D2} " + new string('<', 1000),
                        Severity = "Error",
                    }
                );
            return plc;
        }
        var report = new CompileCheckReport { OverallState = "Error" };
        report.Plcs.Add(Plc("PLC_1", 20));
        report.Plcs.Add(Plc("PLC_2", 2));
        var original = report.Plcs[0].Messages.ToList();

        CompileReportProjection.BoundSerializedReport(report);

        var kept = report.Plcs[0].Messages;
        Assert.InRange(kept.Count, 1, 19);
        Assert.Equal(original.Take(kept.Count), kept);
        Assert.Empty(report.Plcs[1].Messages);
        Assert.All(report.Plcs, plc => Assert.Single(plc.DiagnosticNotes));
    }

    private static CompileReportProjection.Projection Observe(
        IEnumerable<Message> roots,
        CompileOwner? owner,
        string? plcName = null,
        string? deviceName = null
    ) =>
        CompileReportProjection.Flatten(
            roots,
            m => m.Description,
            m => m.Path,
            m => m.Severity,
            m => m.Children,
            new CompileReportProjection.Budget(),
            owner,
            observation: true,
            plcName,
            deviceName
        );

    private static CompileReportProjection.Projection Flatten(
        IEnumerable<Message> roots,
        CompileReportProjection.Budget? budget = null
    ) =>
        CompileReportProjection.Flatten(
            roots,
            m => m.Description,
            m => m.Path,
            m => m.Severity,
            m => m.Children,
            budget ?? new CompileReportProjection.Budget(),
            owner: null,
            observation: false
        );

    private sealed record Message(string Description, string Path, string Severity)
    {
        public List<Message> Children { get; } = new();
    }
}
