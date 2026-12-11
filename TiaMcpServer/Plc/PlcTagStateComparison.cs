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
    public static (IReadOnlyList<PlcTagStateDifference> Differences, int UnreadableCount) Compare(
        PlcOperationRequest request,
        PlcTagStateInfo before,
        PlcTagStateInfo observed
    )
    {
        var differences = new List<PlcTagStateDifference>();
        var unreadableCount = 0;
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
        return (differences, unreadableCount);

        void Check(string property, string? requested, string? previous, string? current)
        {
            if (previous is null || current is null)
            {
                unreadableCount++;
                return;
            }

            var expected = requested ?? previous;
            var equal = property switch
            {
                "dataType" => string.Equals(expected, current, StringComparison.OrdinalIgnoreCase),
                "logicalAddress" => PlcAddresses.Normalize(expected)
                    == PlcAddresses.Normalize(current),
                _ => string.Equals(expected, current, StringComparison.Ordinal),
            };
            if (!equal)
                differences.Add(
                    new(
                        property,
                        requested is null ? "unrequestedChange" : "mismatch",
                        requested,
                        previous,
                        current
                    )
                );
        }
    }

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
