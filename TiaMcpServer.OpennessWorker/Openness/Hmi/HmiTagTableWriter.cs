using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiTags;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;
using static TiaMcpServer.OpennessWorker.Openness.Hmi.HmiWriteRun;

namespace TiaMcpServer.OpennessWorker.Openness.Hmi;

public static class HmiTagTableWriter
{
    private const int MaxPriorTagItems = 49;

    private static HmiTagTableComposition Tables(HmiSoftware software, string? path)
    {
        var tables = software.TagTables;
        var groups = software.TagTableGroups;
        if (path is not null)
            foreach (var segment in path.Split('/'))
            {
                var group =
                    groups.Find(segment)
                    ?? throw new WorkerOperationException(
                        WorkerFailureCategories.TargetNotFound,
                        $"Tag table group '{path}' was not found."
                    );
                tables = group.TagTables;
                groups = group.Groups;
            }
        return tables;
    }

    public static HmiWriteOutcomeInfo Create(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var outcome = HmiWriteExecutionScope.StartOutcome(write.TableName!);
        try
        {
            var tables = Tables(software, write.GroupPath);
            HmiWriteExecutionScope.RecordTarget(
                HmiWriteExecutionTargetInfo.TagTable,
                originalName: null,
                attemptedName: write.TableName
            );
            HmiTagTable? created = null;
            Set(outcome, "Create", () => created = tables.Create(write.TableName!));
            HmiWriteExecutionScope.ObserveResultingName(() => created!.Name);
            return outcome;
        }
        catch (EngineeringException ex)
        {
            if (outcome.AppliedProperties.Count == 0)
                outcome.Cleanup = HmiCleanupStates.NotNeeded;
            throw Failure(ex, outcome);
        }
    }

    public static HmiWriteOutcomeInfo Update(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var outcome = HmiWriteExecutionScope.StartOutcome(write.NewName!);
        try
        {
            var target = Find(software, write.TableName!);
            HmiWriteExecutionScope.RecordTarget(
                HmiWriteExecutionTargetInfo.TagTable,
                () => target.Name,
                write.NewName
            );
            Set(outcome, "Name", () => target.Name = write.NewName!);
            HmiWriteExecutionScope.ObserveResultingName(() => target.Name);
            return outcome;
        }
        catch (EngineeringException ex)
        {
            throw Failure(ex, outcome);
        }
    }

    public static HmiWriteOutcomeInfo Delete(HmiSoftware software, HmiWriteRequestInfo write)
    {
        var outcome = HmiWriteExecutionScope.StartOutcome(write.TableName!);
        try
        {
            var target = Find(software, write.TableName!);
            var tableName = target.Name;
            HmiWriteExecutionScope.RecordTarget(
                HmiWriteExecutionTargetInfo.TagTable,
                () => tableName,
                attemptedName: null
            );
            ObserveAffectedTags(target, tableName, write.TagCandidates);
            Set(outcome, "Delete", target.Delete);
            return outcome;
        }
        catch (EngineeringException ex)
        {
            throw Failure(ex, outcome);
        }
    }

    private static void ObserveAffectedTags(
        HmiTagTable table,
        string tableName,
        List<HmiWriteTagCandidateInfo>? candidates
    )
    {
        if (candidates is null || candidates.Count == 0)
            return;

        foreach (var candidate in candidates.Take(MaxPriorTagItems))
        {
            if (
                candidate is null
                || string.IsNullOrWhiteSpace(candidate.TagName)
                || !HmiWriteExecutionScope.MatchesOwner(candidate)
            )
                continue;

            var matchedName = HmiWriteExecutionScope.Observe(() =>
            {
                var match = table.Tags.Find(candidate.TagName);
                return
                    match is not null
                    && string.Equals(
                        match.TagTableName,
                        tableName,
                        StringComparison.OrdinalIgnoreCase
                    )
                    ? match.Name
                    : null;
            });
            if (matchedName is not null)
                HmiWriteExecutionScope.RecordAffectedTag(matchedName);
        }
    }

    private static HmiTagTable Find(HmiSoftware software, string name)
    {
        var matches = AllTables(software.TagTables, software.TagTableGroups)
            .Where(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 0)
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"Tag table '{name}' was not found."
            );
        if (matches.Count > 1)
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetAmbiguous,
                $"Several tag tables are named '{name}'."
            );
        return matches[0];
    }

    private static IEnumerable<HmiTagTable> AllTables(
        IEnumerable<HmiTagTable> tables,
        IEnumerable<HmiTagTableGroup> groups
    )
    {
        foreach (var table in tables)
            yield return table;
        foreach (var group in groups)
        foreach (var table in AllTables(group.TagTables, group.Groups))
            yield return table;
    }
}
