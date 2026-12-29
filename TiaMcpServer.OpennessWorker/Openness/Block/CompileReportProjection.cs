using System.Reflection;
using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal static class CompileReportProjection
{
    private const int MaxDepth = 16;
    private const int MaxMessages = 200;
    private const int MaxFieldCharacters = 1024;
    private const int MaxTextCharacters = 32000;
    private const int MaxSerializedCharacters = 60000;
    private const string OmissionNote =
        "Some compiler diagnostics were omitted or shortened because a report limit was reached or a detail could not be read.";

    // Default escaping and retained nulls conservatively cover the worker's compact camel-case
    // payload (which omits nulls) and the host's presentation of this document.
    private static readonly JsonSerializerOptions ReportJson = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    internal sealed class Budget
    {
        internal int MessageCount;
        internal int TextCharacters;
        internal bool Exhausted =>
            MessageCount >= MaxMessages || TextCharacters >= MaxTextCharacters;

        internal string TakeText(string text, Projection projection)
        {
            var kept = TakeText(text, MaxFieldCharacters);
            projection.WasTruncated |= kept.Length < text.Length;
            return kept;
        }

        internal string TakeText(string text, int fieldLimit)
        {
            var length = Math.Min(
                text.Length,
                Math.Min(fieldLimit, MaxTextCharacters - TextCharacters)
            );
            if (
                length > 0
                && length < text.Length
                && char.IsHighSurrogate(text[length - 1])
                && char.IsLowSurrogate(text[length])
            )
                length--;

            TextCharacters += length;
            return length == text.Length ? text : text.Substring(0, length);
        }
    }

    internal sealed class Projection
    {
        public List<CompileMessageInfo> Messages { get; } = new List<CompileMessageInfo>();
        public bool WasTruncated { get; set; }

        /// <summary>Set when a row may be missing (limit or unreadable detail), not for text cuts.</summary>
        internal bool RowsIncomplete { get; set; }

        public int? TargetErrorCount { get; set; }
        public int? OtherErrorCount { get; set; }

        internal void MarkRowsIncomplete()
        {
            WasTruncated = true;
            RowsIncomplete = true;
        }
    }

    /// <summary>
    /// Flattens the compiler message tree depth-first. With <paramref name="observation"/> false
    /// (<c>compile_check</c>) every node is a row in tree order. With it true (import outcomes),
    /// container rows (empty description) are dropped, each row carries its object label, rows
    /// are owner-tagged when <paramref name="owner"/>'s object node is found, and rows are ranked.
    /// The PLC node is at depth 1, or at depth 2 below a depth-1 node labelled
    /// <paramref name="deviceName"/> when the depth-2 label is <paramref name="plcName"/> (a
    /// PC-based controller's report); target and object matching start at that PLC node.
    /// </summary>
    public static Projection Flatten<TMessage>(
        IEnumerable<TMessage> roots,
        Func<TMessage, string> readDescription,
        Func<TMessage, string> readPath,
        Func<TMessage, string> readSeverity,
        Func<TMessage, IEnumerable<TMessage>> readChildren,
        Budget budget,
        CompileOwner? owner,
        bool observation,
        string? plcName = null,
        string? deviceName = null
    )
    {
        var projection = new Projection();
        // labels[i] is the Path label at depth i + 1 of the node being visited.
        var labels = new List<string?>();
        var targetRows = new HashSet<CompileMessageInfo>();
        var targetDepth = 0;
        var targetLocated = false;
        Visit(roots, 1);
        if (observation)
            CompleteObservation(projection, targetRows, targetLocated);
        return projection;

        // Depth is one-based. On exhaustion, look at at most one additional element to
        // distinguish exact-boundary completion (including an empty next PLC) from omission.
        bool Visit(IEnumerable<TMessage> messages, int depth)
        {
            try
            {
                foreach (var message in messages)
                {
                    if (depth > MaxDepth)
                    {
                        projection.MarkRowsIncomplete();
                        return true;
                    }
                    if (budget.Exhausted)
                    {
                        projection.MarkRowsIncomplete();
                        return false;
                    }

                    var description = ReadText(readDescription, message);
                    var path = ReadText(readPath, message);
                    labels.RemoveRange(depth - 1, labels.Count - (depth - 1));
                    labels.Add(path);
                    var frame = DeviceFrame(labels);
                    if (
                        observation
                        && targetDepth == 0
                        && owner?.IsTargetNode(labels, frame) == true
                    )
                    {
                        targetDepth = depth;
                        targetLocated = true;
                    }

                    if (!observation || !string.IsNullOrWhiteSpace(description))
                    {
                        budget.MessageCount++;
                        var row = new CompileMessageInfo
                        {
                            Description = budget.TakeText(Sanitize(description), projection),
                            Path = budget.TakeText(Sanitize(path), projection),
                            Severity = ReadText(readSeverity, message, "Information"),
                        };
                        if (observation)
                        {
                            var objectLabel = ObjectOf(labels, frame);
                            row.Object = objectLabel is null
                                ? null
                                : budget.TakeText(Sanitize(objectLabel), projection);
                            if (targetDepth != 0)
                                targetRows.Add(row);
                        }
                        projection.Messages.Add(row);
                    }

                    IEnumerable<TMessage>? children = null;
                    try
                    {
                        children = readChildren(message);
                    }
                    catch (Exception ex) when (IsExpectedDetailFailure(ex))
                    {
                        projection.MarkRowsIncomplete();
                    }
                    if (children != null && !Visit(children, depth + 1))
                        return false;
                    if (targetDepth == depth)
                        targetDepth = 0;
                }
            }
            catch (Exception ex) when (IsExpectedDetailFailure(ex))
            {
                // Enumeration/disposal can also cross the Siemens remoting boundary.
                projection.MarkRowsIncomplete();
            }

            return true;
        }

        // 1 when the depth-1 node is the compiled device above the PLC node, else 0.
        int DeviceFrame(List<string?> stack) =>
            stack.Count >= 2
            && deviceName != null
            && plcName != null
            && string.Equals(stack[0], deviceName, StringComparison.Ordinal)
            && string.Equals(stack[1], plcName, StringComparison.Ordinal)
                ? 1
                : 0;

        string Sanitize(string text)
        {
            var sanitized = CompileDiagnosticSanitizer.Sanitize(text, out var removed);
            if (removed)
                projection.WasTruncated = true;
            return sanitized;
        }

        string ReadText(Func<TMessage, string> read, TMessage message, string fallback = "")
        {
            try
            {
                return read(message) ?? fallback;
            }
            catch (Exception ex) when (IsExpectedDetailFailure(ex))
            {
                projection.MarkRowsIncomplete();
                return fallback;
            }
        }
    }

    // The first object-label node below the category (two levels below the PLC node) with the
    // user-group labels above it; null outside any object node (summary, safety, consistency).
    private static string? ObjectOf(List<string?> labels, int frame)
    {
        var start = frame + 2;
        for (var index = start; index < labels.Count; index++)
        {
            if (CompileObjectLabel.IsObjectLabel(labels[index]))
                return string.Join("/", labels.GetRange(start, index - start + 1));
        }
        return null;
    }

    private static void CompleteObservation(
        Projection projection,
        HashSet<CompileMessageInfo> targetRows,
        bool targetLocated
    )
    {
        if (targetLocated)
        {
            foreach (var row in projection.Messages)
                row.Owner = targetRows.Contains(row) ? "target" : "other";
            if (!projection.RowsIncomplete)
            {
                projection.TargetErrorCount = projection.Messages.Count(row =>
                    row.Owner == "target" && row.Severity == "Error"
                );
                projection.OtherErrorCount = projection.Messages.Count(row =>
                    row.Owner == "other" && row.Object != null && row.Severity == "Error"
                );
            }
        }

        // Stable: target errors/warnings, other errors/warnings, target information, rest.
        // Without a located target: errors/warnings, then rest. Trailing removal then drops
        // the least important rows first.
        var ranked = projection
            .Messages.OrderBy(row =>
            {
                var problem = row.Severity == "Error" || row.Severity == "Warning";
                if (!targetLocated)
                    return problem ? 0 : 1;
                var target = row.Owner == "target";
                return problem ? (target ? 0 : 1) : (target ? 2 : 3);
            })
            .ToList();
        projection.Messages.Clear();
        projection.Messages.AddRange(ranked);
    }

    private static bool IsExpectedDetailFailure(Exception exception)
    {
        // Reflection is a transport wrapper, not evidence that a failure is recoverable.
        // Keep this projection seam Siemens-free and reject derived/infrastructure faults.
        while (
            exception is TargetInvocationException reflection && reflection.InnerException != null
        )
            exception = reflection.InnerException;
        return exception.GetType() == typeof(InvalidOperationException);
    }

    public static void NoteOmission(PlcCompileInfo plc)
    {
        if (!plc.DiagnosticNotes.Contains(OmissionNote))
            plc.DiagnosticNotes.Add(OmissionNote);
    }

    public static void BoundSerializedReport(CompileCheckReport report)
    {
        // Raw field limits alone do not bound JSON: one UTF-16 character can become six
        // serialized characters. Drop trailing rows or invocation errors in reverse PLC order.
        // Keep identities, totals and fixed failure notes. Never cut serialized JSON text.
        var plcIndex = report.Plcs.Count - 1;
        while (JsonSerializer.Serialize(report, ReportJson).Length >= MaxSerializedCharacters)
        {
            while (
                plcIndex >= 0
                && report.Plcs[plcIndex] is { Messages.Count: 0, EngineeringError: null }
            )
                plcIndex--;

            if (plcIndex < 0)
                throw new InvalidOperationException(
                    "Compile report metadata exceeds the response limit. Compilation may have run; inspect the current in-memory project state before deciding whether to retry."
                );

            var plc = report.Plcs[plcIndex];
            if (plc.Messages.Count > 0)
            {
                plc.Messages.RemoveAt(plc.Messages.Count - 1);
                NoteOmission(plc);
            }
            else
            {
                // The fixed failure note already says details are unavailable. A second
                // note could be larger than the error we just removed.
                plc.EngineeringError = null;
                plc.DiagnosticNotes.Remove(OmissionNote);
            }
        }
    }
}
