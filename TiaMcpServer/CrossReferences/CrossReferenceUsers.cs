using TiaMcpServer.Contracts.CrossReferences;

namespace TiaMcpServer.CrossReferences;

public sealed record CrossReferenceUser(
    string Name,
    string TypeName,
    string? Path,
    IReadOnlyList<string> ReferenceTypes
);

public static class CrossReferenceUsers
{
    public static IReadOnlySet<string> HmiTagUsers { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "UsedBy" };

    public static (IReadOnlyList<CrossReferenceUser> Users, bool Complete) Collect(
        CrossReferenceReport report,
        IReadOnlySet<string>? referenceTypes,
        bool includeChildSources
    )
    {
        var users = new List<CrossReferenceUser>();

        void Visit(IEnumerable<CrossReferenceSourceInfo> sources)
        {
            foreach (var source in sources)
            {
                foreach (var reference in source.References)
                {
                    if (
                        referenceTypes is not null
                        && !reference.Locations.Any(location =>
                            referenceTypes.Contains(location.ReferenceType)
                        )
                    )
                        continue;

                    var locationTypes = reference
                        .Locations.Select(location => location.ReferenceType)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(type => type, StringComparer.Ordinal)
                        .ToArray();
                    users.Add(
                        new(reference.Name, reference.TypeName, reference.Path, locationTypes)
                    );
                }

                if (includeChildSources)
                    Visit(source.Children);
            }
        }

        Visit(report.Sources);
        var complete =
            report.IsComplete
            && report.OmittedSourceCount == 0
            && report.OwnerQueryCount == report.SuccessfulOwnerQueryCount;
        return (users, complete);
    }
}
