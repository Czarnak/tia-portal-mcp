using TiaMcpServer.Contracts.Plc;

namespace TiaMcpServer.Plc;

public sealed record PlcTagStateDifference(
    string Property,
    string Kind,
    string? Requested,
    string Before,
    string Observed
);

internal static class PlcTagStateComparison
{
    internal const string Applied = "applied";
    internal const string Mismatch = "mismatch";
    internal const string UnrequestedChange = "unrequestedChange";

    // STEP 7 V21 "Overview of the valid data types" and "Permissible addresses and data types of PLC tags".
    private static readonly HashSet<string> BuiltInTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Any",
        "Array",
        "Bool",
        "Byte",
        "Char",
        "Counter",
        "Date",
        "Date_And_LTime",
        "Date_And_Time",
        "DInt",
        "DT",
        "DTL",
        "DWord",
        "Int",
        "LDT",
        "LInt",
        "LReal",
        "LTime",
        "LTime_Of_Day",
        "LTOD",
        "LWord",
        "Pointer",
        "Real",
        "S5Time",
        "SInt",
        "String",
        "Struct",
        "Time",
        "Time_Of_Day",
        "Timer",
        "TOD",
        "UDInt",
        "UInt",
        "ULInt",
        "USInt",
        "Variant",
        "WChar",
        "Word",
        "WString",
    };

    /// <summary>
    /// Compares the observed tag with the request. <paramref name="includeApplied"/> also lists
    /// requested properties that reached their requested value, for an update that then failed.
    /// </summary>
    public static (
        IReadOnlyList<PlcTagStateDifference> Differences,
        IReadOnlyList<string> Unreadable
    ) Compare(
        PlcOperationRequest request,
        PlcTagStateInfo before,
        PlcTagStateInfo observed,
        bool includeApplied = false
    )
    {
        var differences = new List<PlcTagStateDifference>();
        var unreadable = new List<string>();
        Check("newName", NonBlank(request.NewName), before.Name, observed.Name);
        Check("dataType", NonBlank(request.DataType), before.DataTypeName, observed.DataTypeName);
        Check(
            "logicalAddress",
            request.LogicalAddress,
            before.LogicalAddress,
            observed.LogicalAddress
        );
        Check(
            "externalAccessible",
            FormatFlag(request.ExternalAccessible),
            FormatFlag(before.ExternalAccessible),
            FormatFlag(observed.ExternalAccessible)
        );
        Check(
            "externalVisible",
            FormatFlag(request.ExternalVisible),
            FormatFlag(before.ExternalVisible),
            FormatFlag(observed.ExternalVisible)
        );
        Check(
            "externalWritable",
            FormatFlag(request.ExternalWritable),
            FormatFlag(before.ExternalWritable),
            FormatFlag(observed.ExternalWritable)
        );
        if (request.Comment is { } changes)
        {
            foreach (
                var culture in changes
                    .Select(x => x.Culture)
                    .Concat(before.Comment?.Select(x => x.Culture) ?? [])
                    .Distinct(StringComparer.OrdinalIgnoreCase)
            )
            {
                string? Text(PlcComment[]? entries) =>
                    entries
                        ?.FirstOrDefault(x =>
                            string.Equals(x.Culture, culture, StringComparison.OrdinalIgnoreCase)
                        )
                        ?.Text;
                Check(
                    $"comment[{culture}]",
                    Text(changes),
                    Text(before.Comment),
                    Text(observed.Comment)
                );
            }
        }
        return (differences, unreadable);

        void Check(string property, string? requested, string? previous, string? current)
        {
            if (previous is null || current is null)
            {
                unreadable.Add(property);
                return;
            }

            var expected = requested ?? previous;
            var equal = property switch
            {
                "dataType" => DataTypesEqual(expected, current),
                "logicalAddress" => PlcAddresses.Normalize(expected)
                    == PlcAddresses.Normalize(current),
                _ => string.Equals(expected, current, StringComparison.Ordinal),
            };
            var kind =
                !equal ? (requested is null ? UnrequestedChange : Mismatch)
                : includeApplied && requested is not null && previous != current ? Applied
                : null;
            if (kind is not null)
                differences.Add(new(property, kind, requested, previous, current));
        }
    }

    private static bool DataTypesEqual(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase)
        || MatchesQuotedUdtName(left, right)
        || MatchesQuotedUdtName(right, left);

    private static bool MatchesQuotedUdtName(string quoted, string name) =>
        quoted.Length == name.Length + 2
        && quoted[0] == '"'
        && quoted[^1] == '"'
        && quoted.AsSpan(1, name.Length).Equals(name.AsSpan(), StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(name)
        // Brackets and dots can be part of a type expression or namespace-qualified reference.
        && !name.Any(c => c is '"' or '[' or ']' or '.' || char.IsControl(c))
        && !BuiltInTypeNames.Contains(name);

    private static string? NonBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? FormatFlag(bool? value) =>
        value switch
        {
            true => "true",
            false => "false",
            null => null,
        };
}
