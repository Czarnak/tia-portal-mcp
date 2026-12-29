using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal static class BlockImportOutcomeProjection
{
    // Diagnostic limits match compile_check (per field, total text, rows). The serialized bound
    // leaves 12,000 characters of the 60,000-character item-budget floor (budgets are raise-only)
    // for the enclosing result members.
    private const int MaxPlcs = 8;
    private const int MaxMessages = 200;
    private const int MaxNotes = 8;
    private const int MaxFieldChars = 256;
    private const int MaxDiagnosticFieldChars = 1_024;
    private const int MaxDiagnosticChars = 32_000;
    private const int MaxSerializedChars = 48_000;

    // Rows stop this far below the text limit so the worker's own notes (the omission note)
    // still fit.
    private const int NoteReserveChars = 2_048;

    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        // Match the host validator's TiaJson.Presentation representation: camelCase with nulls.
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static BlockImportOutcomeInfo Project(BlockImportOutcomeInfo source)
    {
        if (source is null)
            throw new ArgumentNullException(nameof(source));

        var omitted = source.CompileDetailsOmitted;
        var report = source.CompileReport is null
            ? null
            : CopyReport(source.CompileReport, ref omitted);
        var result = CopyOutcome(source, report, omitted);

        while (JsonSerializer.Serialize(result, JsonOptions).Length > MaxSerializedChars)
        {
            if (report is null)
                throw new InvalidOperationException(
                    "Block import outcome metadata exceeds its response limit."
                );

            // Rows are ranked (least important last), so trailing rows go first.
            if (
                RemoveLastMessage(report)
                || RemoveLastEngineeringError(report)
                || RemoveLastNote(report)
                || ShortenMetadata(report)
            )
            {
                omitted = true;
                result = CopyOutcome(source, report, omitted);
                continue;
            }

            if (report.Plcs.Count > 0)
            {
                report.Plcs.RemoveAt(report.Plcs.Count - 1);
                omitted = true;
                result = CopyOutcome(source, report, omitted);
                continue;
            }

            throw new InvalidOperationException(
                "Block import outcome metadata exceeds its response limit."
            );
        }

        return result;
    }

    private static BlockImportOutcomeInfo CopyOutcome(
        BlockImportOutcomeInfo source,
        CompileCheckReport? report,
        bool omitted
    ) =>
        new BlockImportOutcomeInfo
        {
            ImportStage = source.ImportStage,
            ImportResultState = source.ImportResultState,
            TargetMutationCommitted = source.TargetMutationCommitted,
            CompileStage = source.CompileStage,
            CompileReport = report,
            CompileDetailsOmitted = omitted,
            FinalReadStage = source.FinalReadStage,
            TargetPresent = source.TargetPresent,
            ContentRelation = "unknown",
            TemporarySourceState = source.TemporarySourceState,
        };

    private static CompileCheckReport CopyReport(CompileCheckReport source, ref bool omitted)
    {
        var report = new CompileCheckReport
        {
            Scope = SafeMetadata(source.Scope, required: true, ref omitted) ?? string.Empty,
            TotalErrorCount = source.TotalErrorCount,
            TotalWarningCount = source.TotalWarningCount,
            OverallState = SafeMetadata(source.OverallState, required: true, ref omitted)
                ?? string.Empty,
        };

        var messageCount = 0;
        var noteCount = 0;
        var diagnosticChars = 0;
        // The caller's own selector, sanitized like every other diagnostic field.
        report.BlockPath = source.BlockPath is null
            ? null
            : Diagnostic(source.BlockPath, ref diagnosticChars, ref omitted);
        var sourcePlcs = source.Plcs ?? new List<PlcCompileInfo>();
        for (var plcIndex = 0; plcIndex < sourcePlcs.Count; plcIndex++)
        {
            if (report.Plcs.Count >= MaxPlcs)
            {
                omitted = true;
                break;
            }

            var sourcePlc = sourcePlcs[plcIndex];
            if (sourcePlc is null)
            {
                omitted = true;
                continue;
            }

            var plc = new PlcCompileInfo
            {
                PlcName = SafeMetadata(sourcePlc.PlcName, required: true, ref omitted)
                    ?? string.Empty,
                DeviceName = SafeMetadata(sourcePlc.DeviceName, required: false, ref omitted),
                State = SafeMetadata(sourcePlc.State, required: true, ref omitted) ?? string.Empty,
                ErrorCount = sourcePlc.ErrorCount,
                WarningCount = sourcePlc.WarningCount,
                TargetErrorCount = sourcePlc.TargetErrorCount,
                OtherErrorCount = sourcePlc.OtherErrorCount,
            };

            foreach (var sourceMessage in sourcePlc.Messages ?? new List<CompileMessageInfo>())
            {
                // A row without text is not evidence; stop once the text budget is spent.
                if (
                    messageCount >= MaxMessages
                    || diagnosticChars >= MaxDiagnosticChars - NoteReserveChars
                )
                {
                    omitted = true;
                    break;
                }
                if (sourceMessage is null)
                {
                    omitted = true;
                    continue;
                }

                plc.Messages.Add(
                    new CompileMessageInfo
                    {
                        Description = Diagnostic(
                            sourceMessage.Description,
                            ref diagnosticChars,
                            ref omitted
                        ),
                        Path = Diagnostic(sourceMessage.Path, ref diagnosticChars, ref omitted),
                        Severity = SafeMetadata(sourceMessage.Severity, required: true, ref omitted)
                            ?? string.Empty,
                        Owner = sourceMessage.Owner is "target" or "other"
                            ? sourceMessage.Owner
                            : null,
                        Object = sourceMessage.Object is null
                            ? null
                            : Diagnostic(sourceMessage.Object, ref diagnosticChars, ref omitted),
                    }
                );
                messageCount++;
            }

            foreach (var sourceNote in sourcePlc.DiagnosticNotes ?? new List<string>())
            {
                if (noteCount >= MaxNotes)
                {
                    omitted = true;
                    break;
                }
                // Notes are worker-authored fixed text; the sanitizer still applies.
                var note = Diagnostic(sourceNote, ref diagnosticChars, ref omitted);
                if (note.Length == 0)
                {
                    omitted = true;
                    continue;
                }
                plc.DiagnosticNotes.Add(note);
                noteCount++;
            }

            if (sourcePlc.EngineeringError is { } error)
            {
                var text = Diagnostic(
                    error,
                    ref diagnosticChars,
                    ref omitted,
                    EngineeringErrorInfo.MaxMessageChars
                );
                if (string.IsNullOrWhiteSpace(text))
                    omitted = true;
                else
                    plc.EngineeringError = text;
            }

            report.Plcs.Add(plc);
        }

        if (sourcePlcs.Count > report.Plcs.Count)
            omitted = true;
        return report;
    }

    private static string? SafeMetadata(string? value, bool required, ref bool omitted)
    {
        if (value is null)
            return required ? string.Empty : null;

        var sanitized = CompileDiagnosticSanitizer.Sanitize(value, out var removed).Trim();
        if (removed)
            omitted = true;
        if (sanitized.Length > MaxFieldChars)
        {
            omitted = true;
            sanitized = TakeWithoutSplittingSurrogate(sanitized, MaxFieldChars);
        }
        return sanitized;
    }

    // Compiler text at compile_check parity: sanitized, then cut to the per-field and total limits.
    private static string Diagnostic(
        string? value,
        ref int usedChars,
        ref bool omitted,
        int fieldLimit = MaxDiagnosticFieldChars
    )
    {
        if (value is null)
            return string.Empty;

        var sanitized = CompileDiagnosticSanitizer.Sanitize(value, out var removed);
        if (removed)
            omitted = true;

        var limit = Math.Min(fieldLimit, Math.Max(0, MaxDiagnosticChars - usedChars));
        if (sanitized.Length > limit)
        {
            sanitized = TakeWithoutSplittingSurrogate(sanitized, limit);
            omitted = true;
        }

        usedChars += sanitized.Length;
        return sanitized;
    }

    private static string TakeWithoutSplittingSurrogate(string value, int length)
    {
        length = Math.Min(length, value.Length);
        if (
            length > 0
            && length < value.Length
            && char.IsHighSurrogate(value[length - 1])
            && char.IsLowSurrogate(value[length])
        )
            length--;
        return value.Substring(0, length);
    }

    private static bool RemoveLastEngineeringError(CompileCheckReport report)
    {
        var plc = report.Plcs.FindLast(p => p.EngineeringError is not null);
        if (plc is null)
            return false;
        plc.EngineeringError = null;
        return true;
    }

    private static bool RemoveLastNote(CompileCheckReport report)
    {
        for (var index = report.Plcs.Count - 1; index >= 0; index--)
        {
            var notes = report.Plcs[index].DiagnosticNotes;
            if (notes.Count == 0)
                continue;
            notes.RemoveAt(notes.Count - 1);
            return true;
        }
        return false;
    }

    private static bool RemoveLastMessage(CompileCheckReport report)
    {
        for (var index = report.Plcs.Count - 1; index >= 0; index--)
        {
            var messages = report.Plcs[index].Messages;
            if (messages.Count == 0)
                continue;
            messages.RemoveAt(messages.Count - 1);
            return true;
        }
        return false;
    }

    private static bool ShortenMetadata(CompileCheckReport report)
    {
        if (CanShorten(report.Scope))
        {
            report.Scope = Shortened(report.Scope);
            return true;
        }
        if (CanShorten(report.BlockPath))
        {
            report.BlockPath = Shortened(report.BlockPath!);
            return true;
        }

        foreach (var plc in report.Plcs)
        {
            if (CanShorten(plc.PlcName))
            {
                plc.PlcName = Shortened(plc.PlcName);
                return true;
            }
            if (CanShorten(plc.DeviceName))
            {
                plc.DeviceName = Shortened(plc.DeviceName!);
                return true;
            }
        }
        return false;
    }

    private static bool CanShorten(string? value) => value is { Length: > 32 };

    private static string Shortened(string value) =>
        TakeWithoutSplittingSurrogate(value, Math.Max(32, value.Length / 2));
}
