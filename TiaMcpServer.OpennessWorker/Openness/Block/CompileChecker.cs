using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

public static class CompileChecker
{
    private static readonly JsonSerializerOptions ObservationJson = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static CompileCheckReport Compile(
        ProjectBase project,
        string? plcName,
        string? blockPath
    )
    {
        var report = CompileCore(
            project,
            plcName,
            blockPath,
            owner: null,
            observation: false,
            out _,
            out _
        );
        CompileReportProjection.BoundSerializedReport(report);
        return report;
    }

    internal static CompileObservationInput CompileObserved(
        ProjectBase project,
        string? plcName,
        string? blockPath,
        CompileOwner? owner
    )
    {
        try
        {
            var report = CompileCore(
                project,
                plcName,
                blockPath,
                owner,
                observation: true,
                out var allInvocationsAvailable,
                out var detailsOmitted
            );
            detailsOmitted |= JsonSerializer.Serialize(report, ObservationJson).Length >= 60_000;
            CompileReportProjection.BoundSerializedReport(report);
            return new CompileObservationInput(
                report,
                targetSelectionAvailable: true,
                sessionAvailable: true,
                allInvocationsAvailable,
                detailsOmitted
            );
        }
        catch (Exception exception) when (!PlcWriteExecutionScope.IsRecoverable(exception))
        {
            return new CompileObservationInput(
                report: null,
                targetSelectionAvailable: true,
                sessionAvailable: false,
                allInvocationsAvailable: false
            );
        }
        catch (Exception)
        {
            return new CompileObservationInput(
                report: null,
                targetSelectionAvailable: false,
                sessionAvailable: true,
                allInvocationsAvailable: false
            );
        }
    }

    private static CompileCheckReport CompileCore(
        ProjectBase project,
        string? plcName,
        string? blockPath,
        CompileOwner? owner,
        bool observation,
        out bool allInvocationsAvailable,
        out bool detailsOmitted
    ) =>
        !string.IsNullOrWhiteSpace(blockPath)
            ? CompileBlock(
                project,
                plcName,
                blockPath!,
                owner,
                observation,
                out allInvocationsAvailable,
                out detailsOmitted
            )
            : CompilePlcSoftware(
                project,
                plcName,
                owner,
                observation,
                out allInvocationsAvailable,
                out detailsOmitted
            );

    private static CompileCheckReport CompileBlock(
        ProjectBase project,
        string? plcName,
        string blockPath,
        CompileOwner? owner,
        bool observation,
        out bool allInvocationsAvailable,
        out bool detailsOmitted
    )
    {
        var address = BlockAddress.Parse(blockPath);
        if (address.PlcName == null && !string.IsNullOrWhiteSpace(plcName))
        {
            address = BlockAddress.Parse(plcName + "/" + blockPath);
        }

        // Without a PLC qualifier this requires a single PLC in the project (target_ambiguous otherwise).
        var selectedPlc = PlcSoftwareLocator.FindUnique(project, address.PlcName);
        // ResolveForExport throws target_not_found on a miss, so Block is set here.
        var target = BlockTargetResolver.ResolveForExport(selectedPlc.Software, address);

        var plc = CompileTarget(
            selectedPlc,
            target.Block!,
            new CompileReportProjection.Budget(),
            owner,
            observation,
            out allInvocationsAvailable,
            out detailsOmitted
        );

        var report = new CompileCheckReport
        {
            Scope = "block",
            BlockPath = blockPath,
            TotalErrorCount = plc.ErrorCount,
            TotalWarningCount = plc.WarningCount,
            OverallState = plc.State,
        };

        report.Plcs.Add(plc);
        return report;
    }

    private static CompileCheckReport CompilePlcSoftware(
        ProjectBase project,
        string? plcName,
        CompileOwner? owner,
        bool observation,
        out bool allInvocationsAvailable,
        out bool detailsOmitted
    )
    {
        var report = new CompileCheckReport { Scope = "plc", OverallState = "Success" };
        var budget = new CompileReportProjection.Budget();
        allInvocationsAvailable = true;
        detailsOmitted = false;

        // Discover every PLC before compiling any: an unreadable device item could hide one.
        var discoveryFailures = new List<string>();
        var plcs = PlcSoftwareLocator.FindEveryPlc(project, plcName, discoveryFailures).ToList();
        if (discoveryFailures.Count > 0)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.WorkerOperationFailed,
                discoveryFailures[0] + " Nothing was compiled."
            );
        }

        foreach (var plc in plcs)
        {
            report.Plcs.Add(
                CompileTarget(
                    plc,
                    plc.Software,
                    budget,
                    owner,
                    observation,
                    out var invocationAvailable,
                    out var plcDetailsOmitted
                )
            );
            allInvocationsAvailable &= invocationAvailable;
            detailsOmitted |= plcDetailsOmitted;
        }

        if (report.Plcs.Count == 0)
        {
            var detail = plcName is null ? string.Empty : $" named '{plcName}'";
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No PLC software{detail} was found in the project."
            );
        }

        foreach (var plc in report.Plcs)
        {
            report.TotalErrorCount += plc.ErrorCount;
            report.TotalWarningCount += plc.WarningCount;
            report.OverallState = WorstState(report.OverallState, plc.State);
        }

        return report;
    }

    private static PlcCompileInfo CompileTarget(
        PlcSoftwareLocator.DiscoveredPlcSoftware selectedPlc,
        object target,
        CompileReportProjection.Budget budget,
        CompileOwner? owner,
        bool observation,
        out bool invocationAvailable,
        out bool detailsOmitted
    )
    {
        CompilerResult? result;
        Exception? invocationFailure = null;
        invocationAvailable = true;
        try
        {
            result = CompileObject(target);
        }
        catch (Exception ex) when (IsExpectedCompileFailure(ex))
        {
            // Compiler/service invocation failed. Keep the selected identity, but no compiler
            // result is known. Never forward the raw exception across the worker boundary; the
            // sanitized, bounded message is exposed only through EngineeringError.
            invocationFailure = ex;
            result = null;
            invocationAvailable = false;
        }

        // Diagnostic access failures must not be mistaken for compiler invocation failures.
        return BuildPlcCompileInfo(
            selectedPlc,
            result,
            invocationFailure,
            budget,
            owner,
            observation,
            out detailsOmitted
        );
    }

    private static bool IsExpectedCompileFailure(Exception exception) =>
        PlcWriteExecutionScope.IsRecoverable(exception)
        && (
            exception is EngineeringException
            || exception.GetType() == typeof(InvalidOperationException)
        );

    private static PlcCompileInfo BuildPlcCompileInfo(
        PlcSoftwareLocator.DiscoveredPlcSoftware selectedPlc,
        CompilerResult? result,
        Exception? invocationFailure,
        CompileReportProjection.Budget budget,
        CompileOwner? owner,
        bool observation,
        out bool detailsOmitted
    )
    {
        detailsOmitted = false;
        var plc = new PlcCompileInfo
        {
            PlcName = selectedPlc.Software.Name,
            DeviceName = selectedPlc.DeviceName,
            State = result == null ? "Error" : MapState(result.State),
            ErrorCount = result?.ErrorCount ?? 0,
            WarningCount = result?.WarningCount ?? 0,
        };
        if (result == null)
        {
            plc.DiagnosticNotes.Add("Compilation failed; compiler details are unavailable.");
            if (invocationFailure is null)
                return plc;

            var reason = CompileDiagnosticSanitizer.Sanitize(
                invocationFailure.Message,
                out detailsOmitted
            );
            if (string.IsNullOrWhiteSpace(reason))
                return plc;

            var kept = budget.TakeText(reason, EngineeringErrorInfo.MaxMessageChars);
            detailsOmitted |= kept.Length < reason.Length;
            if (string.IsNullOrWhiteSpace(kept))
                return plc;

            plc.EngineeringError = kept;
            if (kept.Length < reason.Length)
                CompileReportProjection.NoteOmission(plc);
            return plc;
        }

        IEnumerable<CompilerResultMessage> messages;
        try
        {
            messages = result.Messages;
        }
        catch (Exception ex) when (IsExpectedCompileFailure(ex))
        {
            // State and totals above are already known, even when message acquisition fails.
            CompileReportProjection.NoteOmission(plc);
            detailsOmitted = true;
            return plc;
        }

        var projection = CompileReportProjection.Flatten(
            messages,
            message => message.Description,
            ReadMessagePath,
            MapMessageSeverity,
            message => message.Messages,
            budget,
            owner,
            observation,
            plc.PlcName,
            plc.DeviceName
        );
        plc.Messages = projection.Messages;
        plc.TargetErrorCount = projection.TargetErrorCount;
        plc.OtherErrorCount = projection.OtherErrorCount;
        if (projection.WasTruncated)
        {
            CompileReportProjection.NoteOmission(plc);
            detailsOmitted = true;
        }
        return plc;
    }

    private static CompilerResult CompileObject(object compilable)
    {
        // Most compilable Openness objects (e.g. PlcSoftware) do not implement
        // ICompilable directly - the capability is exposed as a service via
        // IEngineeringServiceProvider.GetService<T>(), not as a type-level
        // interface, so reflecting over GetInterfaces() never finds it.
        if (compilable is IEngineeringServiceProvider serviceProvider)
        {
            var compilableService = serviceProvider.GetService<ICompilable>();
            if (compilableService != null)
            {
                return compilableService.Compile();
            }
        }

        var compileMethod = FindCompileMethod(compilable.GetType());
        if (compileMethod == null)
        {
            throw new InvalidOperationException(
                $"Object '{compilable.GetType().Name}' does not expose a Compile method."
            );
        }

        try
        {
            return (CompilerResult)compileMethod.Invoke(compilable, null)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private static MethodInfo? FindCompileMethod(Type type)
    {
        var compileMethod = type.GetMethod("Compile", BindingFlags.Instance | BindingFlags.Public);
        if (compileMethod != null)
        {
            return compileMethod;
        }

        foreach (var interfaceType in type.GetInterfaces())
        {
            compileMethod = interfaceType.GetMethod(
                "Compile",
                BindingFlags.Instance | BindingFlags.Public
            );
            if (compileMethod != null)
            {
                return compileMethod;
            }
        }

        return null;
    }

    private static string MapState(CompilerResultState state)
    {
        switch (state)
        {
            case CompilerResultState.Success:
                return "Success";
            case CompilerResultState.Warning:
                return "Warning";
            case CompilerResultState.Error:
                return "Error";
            default:
                return state.ToString();
        }
    }

    private static string MapMessageSeverity(CompilerResultMessage message)
    {
        // Counts may include child messages. The row's own State is authoritative.
        // Resolve reflectively because the compile-time stubs may omit this property.
        var property = message.GetType().GetProperty("State")
            ?? throw new InvalidOperationException("Compiler message state is unavailable.");
        var state = ReadMessageProperty(property, message)?.ToString();
        return state == "Error" ? "Error"
            : state == "Warning" ? "Warning"
            : "Information";
    }

    private static string ReadMessagePath(CompilerResultMessage message)
    {
        // Path is not declared on the compile-time Openness stub; resolved at runtime from the full V21 assembly.
        var property = message.GetType().GetProperty("Path")
            ?? throw new InvalidOperationException("Compiler message path is unavailable.");
        return ReadMessageProperty(property, message)?.ToString() ?? string.Empty;
    }

    private static object? ReadMessageProperty(PropertyInfo property, CompilerResultMessage message)
    {
        try
        {
            return property.GetValue(message, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            Exception failure = ex.InnerException;
            while (
                failure is TargetInvocationException reflection && reflection.InnerException != null
            )
                failure = reflection.InnerException;
            ExceptionDispatchInfo.Capture(failure).Throw();
            throw;
        }
    }

    private static string WorstState(string current, string candidate)
    {
        if (current == "Error" || candidate == "Error")
        {
            return "Error";
        }

        if (current == "Warning" || candidate == "Warning")
        {
            return "Warning";
        }

        return "Success";
    }
}
