using System.Runtime.ExceptionServices;
using Siemens.Engineering;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

internal static class HmiWriteRun
{
    internal static HmiWriteOutcomeInfo Create<TComposition, T>(
        string objectName,
        string objectKind,
        Func<TComposition> getComposition,
        Func<TComposition, T> create,
        Func<TComposition, string, T?> find,
        Func<T, string> readName,
        Action<T> delete,
        Action<T, HmiWriteOutcomeInfo> apply,
        string? alarmKind = null
    )
        where T : class
    {
        var outcome = HmiWriteExecutionScope.StartOutcome(objectName);
        TComposition composition = default!;
        T? created = null;
        var cleanupName = objectName;
        try
        {
            outcome.FailedProperty = "Create";
            composition = getComposition();
            HmiWriteExecutionScope.RecordTarget(
                objectKind,
                originalName: null,
                attemptedName: objectName,
                alarmKind
            );
            Set(outcome, "Create", () => created = create(composition));
            cleanupName =
                HmiWriteExecutionScope.ObserveResultingName(() => readName(created!)) ?? objectName;
            apply(created!, outcome);
            return outcome;
        }
        catch (Exception ex) when (ex is EngineeringException or WorkerOperationException)
        {
            if (created is null)
                outcome.Cleanup = HmiCleanupStates.NotNeeded;
            else if (HmiWriteExecutionScope.IsRecoverable(ex))
                Cleanup(outcome, objectKind, created, () => find(composition, cleanupName), delete);

            throw Failure(ex, outcome);
        }
    }

    internal static void Set(HmiWriteOutcomeInfo outcome, string property, Action action) =>
        Stage(
            outcome,
            property,
            () =>
            {
                HmiWriteExecutionScope.MarkPossible();
                action();
            }
        );

    internal static void SetText(
        HmiWriteOutcomeInfo outcome,
        string property,
        Func<MultilingualText> readText,
        IReadOnlyList<HmiText> values
    ) => Stage(outcome, property, () => HmiTextMapper.Write(readText(), values));

    private static void Stage(HmiWriteOutcomeInfo outcome, string property, Action action)
    {
        outcome.FailedProperty = property;
        action();
        outcome.AppliedProperties.Add(property);
        outcome.FailedProperty = null;
    }

    private static void Cleanup<T>(
        HmiWriteOutcomeInfo outcome,
        string objectKind,
        T created,
        Func<T?> find,
        Action<T> delete
    )
        where T : class
    {
        outcome.Cleanup = HmiCleanupStates.NotNeeded;
        try
        {
            var found = find();
            if (found is null)
                return;
            if (!object.Equals(found, created))
                throw new InvalidOperationException(
                    $"Created {objectKind} identity changed; cleanup refused."
                );

            delete(found);
            outcome.Cleanup = HmiCleanupStates.Deleted;
        }
        catch (Exception cleanup)
        {
            outcome.Cleanup = HmiCleanupStates.Failed;
            outcome.CleanupMessage = cleanup.Message;
            if (!HmiWriteExecutionScope.IsRecoverable(cleanup))
                throw;
        }
    }

    internal static WorkerOperationException Failure(Exception ex, HmiWriteOutcomeInfo outcome)
    {
        if (ex is WorkerOperationException failure)
            return new(
                failure.FailureCategory,
                ex.Message,
                failure.Warnings,
                hmiWriteOutcome: outcome,
                engineeringError: failure.EngineeringError
            );
        if (ex is not EngineeringException engineering)
        {
            ExceptionDispatchInfo.Capture(ex).Throw();
            throw ex; // unreachable
        }
        var category = WorkerExecution.Classify(engineering, true);
        return new(
            category,
            WorkerExecution.FailureMessage(engineering, category),
            hmiWriteOutcome: outcome,
            engineeringError: WorkerExecution.Describe(engineering)
        );
    }
}
