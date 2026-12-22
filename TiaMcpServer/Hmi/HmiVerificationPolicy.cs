using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;
using static TiaMcpServer.Contracts.Hmi.HmiWriteExecutionTargetInfo;

namespace TiaMcpServer.Hmi;

/// <summary>Tracks actual HMI identity and potential mutation for one ordered apply.</summary>
internal sealed class HmiVerificationPolicy : IWriteVerificationPolicy<HmiWriteOperationRequest>
{
    private sealed record Attempt(
        HmiWriteExecutionInfo? Evidence,
        bool Success,
        bool MayHaveChanged
    );

    private readonly Dictionary<string, Attempt> _attempts = new(StringComparer.Ordinal);
    private readonly List<HmiWriteOperationRequest> _items = [];

    public string ReadTool => "hmi_read";
    public IReadOnlyList<HmiWriteOperationRequest> Items => _items;

    public void Record(HmiWriteOperationRequest item, WorkerCallResult result)
    {
        _attempts.Add(
            item.OperationId,
            new(
                result.HmiWriteExecution,
                result.Success,
                HmiWriteExecutionContract.MayHaveMutated(result)
            )
        );
        _items.Add(item);
    }

    public List<HmiWriteTagCandidateInfo> TagCandidates() =>
        _items
            .Where(i => i.Operation is "create_tag" or "update_tag")
            .Select(i => _attempts[i.OperationId])
            .Where(a => a.Success)
            .Select(a => a.Evidence?.Target)
            .OfType<HmiWriteExecutionTargetInfo>()
            .Select(t =>
                (Target: t, CurrentName: t.ResultingName ?? t.AttemptedName ?? t.OriginalName)
            )
            .Where(t => t.CurrentName is not null)
            .DistinctBy(t => Key(t.Target, Tag, t.CurrentName!))
            .Select(t => new HmiWriteTagCandidateInfo
            {
                DeviceName = t.Target.DeviceName,
                SoftwareName = t.Target.SoftwareName,
                TagName = t.CurrentName!,
            })
            .ToList();

    public bool HasReadBack(HmiWriteOperationRequest item) => false;

    public bool MayHaveChanged(HmiWriteOperationRequest item, StructuredOperationItem outcome) =>
        _attempts[item.OperationId].MayHaveChanged;

    public Task<WriteOperationVerification> ReadBackAsync(
        HmiWriteOperationRequest item,
        StructuredOperationFailure? failure
    ) => throw new NotSupportedException();

    public IReadOnlyList<string> ObjectKeys(HmiWriteOperationRequest item, bool asLater)
    {
        var attempt = _attempts[item.OperationId];
        if (attempt.Evidence?.Target is not { } target)
            return asLater && attempt.MayHaveChanged ? PossibleKeys(item) : [];

        // A create or rename can succeed while its resulting name is unreadable. Matching too much
        // only asks the caller to inspect current state, so the attempted name stands in.
        var resultingName = target.ResultingName
            ?? (attempt.Success || asLater && attempt.MayHaveChanged ? target.AttemptedName : null);
        var keys = new[] { target.OriginalName, resultingName }
            .OfType<string>()
            .Select(name => Key(target, target.Kind, name, target.AlarmKind));
        if (asLater && item.Operation == "delete_tag_table")
            keys = keys.Concat(
                attempt.Evidence.AffectedTagNames.Select(name => Key(target, Tag, name))
            );
        return keys.Distinct(StringComparer.Ordinal).ToArray();
    }

    private string[] PossibleKeys(HmiWriteOperationRequest item)
    {
        var owners = _items
            .TakeWhile(earlier => earlier.OperationId != item.OperationId)
            .Select(earlier =>
                (earlier.HmiName, Target: _attempts[earlier.OperationId].Evidence?.Target)
            )
            .Where(e => e.Target is not null && MatchesOwner(item.HmiName, e.HmiName, e.Target))
            .Select(e => e.Target!)
            .DistinctBy(t => (t.DeviceName.ToUpperInvariant(), t.SoftwareName.ToUpperInvariant()))
            .Take(2)
            .ToArray();
        if (owners.Length != 1)
            return [];

        var (kind, name) = item.Operation switch
        {
            "create_tag_table" or "update_tag_table" or "delete_tag_table" => (
                TagTable,
                item.TableName
            ),
            "create_tag" or "update_tag" or "delete_tag" => (Tag, item.TagName),
            "create_alarm" or "update_alarm" or "delete_alarm" => (Alarm, item.AlarmName),
            _ => throw new InvalidOperationException("Unknown HMI write operation."),
        };
        return new[] { name, item.NewName }
            .OfType<string>()
            .Select(n => Key(owners[0], kind, n, item.AlarmKind))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static bool MatchesOwner(
        string? selector,
        string? earlierSelector,
        HmiWriteExecutionTargetInfo observed
    ) =>
        selector is null
            ? earlierSelector is null
            : string.Equals(selector, observed.DeviceName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(
                    selector,
                    observed.SoftwareName,
                    StringComparison.OrdinalIgnoreCase
                );

    private static string Key(
        HmiWriteExecutionTargetInfo owner,
        string kind,
        string name,
        string? alarmKind = null
    ) =>
        CanonicalJson.Serialize(
            new[]
            {
                "hmi",
                owner.DeviceName.ToUpperInvariant(),
                owner.SoftwareName.ToUpperInvariant(),
                kind,
                alarmKind ?? "",
                name.ToUpperInvariant(),
            }
        );
}
