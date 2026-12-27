using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Shared;

namespace TiaMcpServer.Contracts.Plc;

/// <summary>Internal inventory hint for previews. The ordinary inventory still resolves the target.</summary>
public sealed record PlcCommentTarget(string? PlcName, string TableName, string Name)
{
    public bool Matches(string? plc, string? device, string table, string name)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        return (
                PlcName is null || comparer.Equals(PlcName, plc) || comparer.Equals(PlcName, device)
            )
            && comparer.Equals(TableName, table)
            && comparer.Equals(Name, name);
    }
}

/// <summary>One language of a PLC tag or user constant's comment. Empty text clears it.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PlcComment(string Culture, string Text)
{
    public static string? Validate(PlcComment[]? comment)
    {
        if (comment is null)
            return null;
        if (comment.Length == 0)
            return "comment must not be empty.";

        var cultures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in comment)
        {
            if (
                entry is null
                || entry.Text is null
                || CultureNameRules.CanonicalName(entry.Culture) is not { } culture
            )
                return "Each comment entry requires a valid non-invariant culture and non-null text.";
            if (!cultures.Add(culture))
                return "comment contains a duplicate culture.";
        }
        return null;
    }
}
