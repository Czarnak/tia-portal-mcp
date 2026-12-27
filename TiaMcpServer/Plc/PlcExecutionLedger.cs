using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

/// <summary>Current execution identity and possible changes; never a preview or simulated project state.</summary>
public sealed class PlcExecutionLedger
{
    private sealed record Entry(
        PlcOperationRequest Requested,
        PlcOperationRequest Execution,
        WorkerCallResult Result
    )
    {
        public PlcWriteExecutionTargetInfo? Target => Result.PlcWriteExecution?.Target;
        public bool MayHaveChanged => PlcWriteExecutionContract.MayHaveMutated(Result);
    }

    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly List<Entry> _entries = new();
    private readonly Dictionary<string, Entry> _byId = new(StringComparer.Ordinal);

    public void Clear()
    {
        _entries.Clear();
        _byId.Clear();
    }

    public void Record(
        PlcOperationRequest requested,
        PlcOperationRequest execution,
        WorkerCallResult result
    )
    {
        var entry = new Entry(requested, execution, result);
        _entries.Add(entry);
        _byId.Add(requested.OperationId, entry);
    }

    public PlcOperationRequest ExecutionItem(PlcOperationRequest item) =>
        _byId.TryGetValue(item.OperationId, out var entry) ? entry.Execution : item;

    public TagMutationResultInfo? UpdateTagState(PlcOperationRequest item)
    {
        if (
            item.Operation != "update_tag"
            || !_byId.TryGetValue(item.OperationId, out var entry)
            || entry.Requested.Operation != "update_tag"
            || !entry.Result.Success
            || string.IsNullOrEmpty(entry.Result.Payload)
        )
            return null;

        try
        {
            return PlcPayloadContract.DecodeTagWrite(item.Operation, entry.Result.Payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Tag states around a failed update_tag, or null when the worker could not read both.</summary>
    public PlcTagUpdateEvidenceInfo? FailedTagUpdate(PlcOperationRequest item) =>
        item.Operation == "update_tag"
        && _byId.TryGetValue(item.OperationId, out var entry)
        && !entry.Result.Success
            ? entry.Result.PlcWriteExecution?.TagUpdate
            : null;

    public IReadOnlyList<PlcOperationRequest> VerificationItems =>
        _entries
            .Where(entry => entry.Result.Success || entry.MayHaveChanged)
            .Select(entry => entry.Execution)
            .ToArray();

    public bool MayHaveChanged(PlcOperationRequest item) =>
        _byId.TryGetValue(item.OperationId, out var entry) && entry.MayHaveChanged;

    /// <summary>A freshly created block cannot be replaced or patched in the same call, including through aliases.</summary>
    public PlcWriteExecutionTargetInfo? EarlierCreatedBlock(PlcOperationRequest item) =>
        item.Operation is "update_block_logic" or "patch_block_logic"
            ? _entries
                .Where(entry => entry.Requested.Operation == "create_block" && entry.Result.Success)
                .FirstOrDefault(entry => entry.Target is { } target && MatchesBlock(item, target))
                ?.Target
            : null;

    /// <summary>A freshly created type cannot be replaced in the same call, including through aliases.</summary>
    public PlcWriteExecutionTargetInfo? EarlierCreatedType(PlcOperationRequest item) =>
        item.Operation == "update_type_content"
            ? _entries
                .Where(entry => entry.Requested.Operation == "create_type" && entry.Result.Success)
                .FirstOrDefault(entry => entry.Target is not null && MatchesRequest(item, entry))
                ?.Target
            : null;

    public IReadOnlyList<string> ObjectKeys(PlcOperationRequest item, bool asLater)
    {
        if (!_byId.TryGetValue(item.OperationId, out var entry))
            return Array.Empty<string>();
        if (entry.Target is not null)
            return CanonicalKeys(entry, asLater);
        if (!asLater || !entry.MayHaveChanged)
            return Array.Empty<string>();

        // An uncertain dispatch can have reached any prior canonical target admitted by its selector.
        // Materialize matching prior keys rather than assigning a fabricated canonical identity.
        return _entries
            .TakeWhile(prior => prior != entry)
            .Where(prior => prior.Target is not null && MatchesRequest(entry.Requested, prior))
            .SelectMany(prior => CanonicalKeys(prior, asLater: false))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<string> CanonicalKeys(Entry entry, bool asLater)
    {
        var target = entry.Target!;
        var scope = $"{target.DeviceName}\n{target.PlcName}\n";
        var table = $"{scope}table\n{target.FolderPath}\n{target.TableName}";
        IEnumerable<string> keys = target.Kind switch
        {
            PlcNameRules.TagTable => new[] { table },
            PlcNameRules.Tag or PlcNameRules.UserConstant => MemberNames(entry)
                .Select(name => $"{table}\n{target.Kind}:{name}"),
            "Type" or PlcNameRules.TypeGroup => new[]
            {
                PathKey(
                    scope,
                    "type",
                    target,
                    target.TypePath!,
                    target.Kind == PlcNameRules.TypeGroup,
                    exactGroup: !asLater || entry.Requested.Operation != "delete_type_group"
                ),
            },
            _ => new[]
            {
                PathKey(
                    scope,
                    "block",
                    target,
                    target.BlockPath!,
                    target.Kind == PlcNameRules.BlockGroup
                ),
            },
        };
        return keys.Select(key => key.ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static IEnumerable<string> MemberNames(Entry entry) =>
        (
            entry.Requested.Operation == "update_tag"
                ? new[] { entry.Target!.Name, entry.Requested.Name }
                : new[] { entry.Target!.Name }
        )
            .OfType<string>()
            .Distinct(Names);

    private static string PathKey(
        string scope,
        string kind,
        PlcWriteExecutionTargetInfo target,
        string path,
        bool group,
        bool exactGroup = false
    )
    {
        var (unit, parts) = Location(target, path);
        var prefix = scope + kind + "\n" + (unit is null ? "root" : "unit:" + unit);
        var parents = group ? parts : parts[..^1];
        var segments = parents.Select(part => "group:" + part);
        if (!group)
            segments = segments.Append(kind + ":" + parts[^1]);
        else if (exactGroup)
            // A group identity is a leaf key. Deletion can still use the group path as a prefix.
            segments = segments.Append("self");
        return prefix + "\n" + string.Join('\n', segments);
    }

    private static (string? Unit, string[] Parts) Location(
        PlcWriteExecutionTargetInfo target,
        string path
    )
    {
        if (target.Kind is "Type" or PlcNameRules.TypeGroup)
        {
            var address = PlcTypeAddress.ParseCanonical(path);
            return (address.UnitName, address.FolderPath.Append(address.TypeName).ToArray());
        }

        // Block paths carry the raw owner, which may itself contain '/'.
        var suffix = path[(target.PlcName.Length + 1)..].Split('/');
        return Names.Equals(suffix[0], "Units") ? (suffix[1], suffix[3..]) : (null, suffix[1..]);
    }

    private static bool MatchesRequest(PlcOperationRequest requested, Entry prior)
    {
        var target = prior.Target!;
        if (!MatchesOwner(requested, target))
            return false;
        if (requested.BlockPath is not null)
            return MatchesBlock(requested, target);
        if (requested.TypePath is not null)
        {
            if (target.Kind is not ("Type" or PlcNameRules.TypeGroup))
                return false;
            var address = PlcTypeAddress.Parse(requested.TypePath);
            var (unit, parts) = Location(target, target.TypePath!);
            if (requested.Operation is "create_type_group" or "delete_type_group")
            {
                if (!Names.Equals(address.UnitName, unit))
                    return false;
                var groupPath = address.FolderPath.Append(address.TypeName);
                if (requested.Operation == "create_type_group")
                    return target.Kind == PlcNameRules.TypeGroup
                        && groupPath.SequenceEqual(parts, Names);

                var groups = target.Kind == PlcNameRules.TypeGroup ? parts : parts[..^1];
                return StartsWith(groups, groupPath.ToArray());
            }
            if (target.Kind != "Type")
                return false;
            return address.IsDeterministic
                ? Names.Equals(address.UnitName, unit)
                    && address.FolderPath.Append(address.TypeName).SequenceEqual(parts, Names)
                : Names.Equals(address.TypeName, parts[^1]);
        }
        if (
            target.Kind
            is not (PlcNameRules.TagTable or PlcNameRules.Tag or PlcNameRules.UserConstant)
        )
            return false;
        if (
            !Names.Equals(requested.TableName, target.TableName)
            || requested.FolderPath is not null
                && !Names.Equals(NormalizeFolder(requested.FolderPath), target.FolderPath)
        )
            return false;
        if (requested.Operation is "create_tag_table" or "delete_tag_table")
            return true;
        var requestedKind = requested.Operation.EndsWith("_user_constant", StringComparison.Ordinal)
            ? PlcNameRules.UserConstant
            : PlcNameRules.Tag;
        return target.Kind == requestedKind
            && MemberNames(prior)
                .Any(name =>
                    Names.Equals(name, requested.Name)
                    || requested.NewName is not null && Names.Equals(name, requested.NewName)
                );
    }

    private static bool MatchesBlock(
        PlcOperationRequest requested,
        PlcWriteExecutionTargetInfo target
    )
    {
        if (
            !MatchesOwner(requested, target)
            || target.Kind is not (PlcNameRules.Block or PlcNameRules.BlockGroup)
        )
            return false;
        var address = BlockAddress.Parse(requested.BlockPath!);
        var (unit, parts) = Location(target, target.BlockPath!);
        var requestedParts = address.FolderPath.Append(address.BlockName).ToArray();
        if (requested.Operation is "create_block_group" or "delete_block_group")
        {
            var groups = target.Kind == PlcNameRules.BlockGroup ? parts : parts[..^1];
            return Names.Equals(address.UnitName, unit) && StartsWith(groups, requestedParts);
        }
        if (target.Kind != PlcNameRules.Block)
            return false;
        if (address.IsDeterministic || requested.Operation == "create_block")
            return Names.Equals(address.UnitName, unit)
                && requestedParts.SequenceEqual(parts, Names);
        return Names.Equals(address.BlockName, parts[^1]);
    }

    private static bool MatchesOwner(PlcOperationRequest item, PlcWriteExecutionTargetInfo target)
    {
        var selector =
            item.BlockPath is not null ? BlockAddress.Parse(item.BlockPath).PlcName
            : item.TypePath is not null ? PlcTypeAddress.Parse(item.TypePath).PlcName
            : item.PlcName;
        return selector is null
            || Names.Equals(selector, target.PlcName)
            || Names.Equals(selector, target.DeviceName);
    }

    private static bool StartsWith(IReadOnlyList<string> path, IReadOnlyList<string> prefix) =>
        path.Count >= prefix.Count
        && prefix
            .Select((segment, index) => Names.Equals(segment, path[index]))
            .All(equal => equal);

    private static string NormalizeFolder(string value) =>
        "/" + string.Join('/', value.Split('/', StringSplitOptions.RemoveEmptyEntries));
}
