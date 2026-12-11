using TiaMcpServer.OpennessWorker.Openness.Plc;

namespace TiaMcpServer.OpennessWorker.Openness.Block;

internal enum CompileOwnerKind
{
    Block,
    Type,
}

/// <summary>
/// The import target as the compiler message tree labels it: PLC node, then (after the
/// UI-language category node, never compared) the exact user-group chain, then an object node
/// <c>Name (FC1)</c> for a block or <c>Name (UDT)</c> for a type. Built from names already
/// resolved before the import.
/// </summary>
internal sealed class CompileOwner
{
    public CompileOwner(
        string plcName,
        IReadOnlyList<string> groupChain,
        string objectName,
        CompileOwnerKind kind
    )
    {
        PlcName = plcName ?? throw new ArgumentNullException(nameof(plcName));
        GroupChain = groupChain ?? throw new ArgumentNullException(nameof(groupChain));
        ObjectName = objectName ?? throw new ArgumentNullException(nameof(objectName));
        Kind = kind;
    }

    public string PlcName { get; }

    public IReadOnlyList<string> GroupChain { get; }

    public string ObjectName { get; }

    public CompileOwnerKind Kind { get; }

    /// <summary>
    /// The owner of a preflight block target, from names resolved before the import; null for a
    /// software-unit block or when the resolver recorded no names (unprobed tree shapes stay
    /// untagged).
    /// </summary>
    internal static CompileOwner? ForBlock(ResolvedBlockTarget target, string targetName) =>
        Create(
            target.PlcName,
            target.GroupNames,
            target.IsSoftwareUnit,
            targetName,
            CompileOwnerKind.Block
        );

    /// <summary>The owner of a preflight type target; same rules as <see cref="ForBlock"/>.</summary>
    internal static CompileOwner? ForType(ResolvedTypeTarget target, string targetName) =>
        Create(
            target.PlcName,
            target.GroupNames,
            target.IsSoftwareUnit,
            targetName,
            CompileOwnerKind.Type
        );

    private static CompileOwner? Create(
        string? plcName,
        IReadOnlyList<string>? groupNames,
        bool isSoftwareUnit,
        string? targetName,
        CompileOwnerKind kind
    ) =>
        isSoftwareUnit
        || string.IsNullOrEmpty(plcName)
        || groupNames is null
        || string.IsNullOrEmpty(targetName)
            ? null
            : new CompileOwner(plcName!, groupNames, targetName!, kind);

    /// <summary>
    /// True when <paramref name="labels"/> (the label stack from depth 1 to the node) denotes the
    /// target object node; the PLC node is at index <paramref name="frame"/> (1 below a device
    /// node).
    /// </summary>
    internal bool IsTargetNode(IReadOnlyList<string?> labels, int frame = 0)
    {
        var depth = labels.Count;
        if (
            depth != frame + GroupChain.Count + 3
            || !string.Equals(labels[frame], PlcName, StringComparison.Ordinal)
        )
            return false;
        for (var index = 0; index < GroupChain.Count; index++)
        {
            if (
                !string.Equals(
                    labels[frame + index + 2],
                    GroupChain[index],
                    StringComparison.Ordinal
                )
            )
                return false;
        }

        var label = labels[depth - 1];
        if (
            label is null
            || label.Length <= ObjectName.Length + 3
            || !label.StartsWith(ObjectName + " (", StringComparison.Ordinal)
            || label[label.Length - 1] != ')'
        )
            return false;
        var suffix = label.Substring(ObjectName.Length + 2, label.Length - ObjectName.Length - 3);
        return Kind == CompileOwnerKind.Type
            ? suffix == "UDT"
            : CompileObjectLabel.IsBlockSuffix(suffix);
    }
}

/// <summary>Object-node labels: <c>^(.+) \((UDT|[A-Z]+\d+)\)$</c>.</summary>
internal static class CompileObjectLabel
{
    public static bool IsObjectLabel(string? label)
    {
        if (label is null || label.Length < 5 || label[label.Length - 1] != ')')
            return false;
        var open = label.LastIndexOf(" (", StringComparison.Ordinal);
        if (open < 1)
            return false;
        var suffix = label.Substring(open + 2, label.Length - open - 3);
        return suffix == "UDT" || IsBlockSuffix(suffix);
    }

    public static bool IsBlockSuffix(string suffix)
    {
        var index = 0;
        while (index < suffix.Length && suffix[index] >= 'A' && suffix[index] <= 'Z')
            index++;
        if (index == 0 || index == suffix.Length)
            return false;
        for (; index < suffix.Length; index++)
        {
            if (suffix[index] < '0' || suffix[index] > '9')
                return false;
        }
        return true;
    }
}
