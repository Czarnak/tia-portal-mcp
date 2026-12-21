using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;

namespace TiaMcpServer.ProjectTree;

internal sealed class ProjectTreeRequestException : Exception
{
    internal ProjectTreeRequestException(string category, string message)
        : base(message)
    {
        Category = category;
    }

    internal string Category { get; }
}

internal sealed record ProjectTreeBrowseRequest(
    IReadOnlyList<ProjectTreeSelectorSegment>? StartSelector = null,
    int? Depth = null,
    int? PageSize = null,
    string? Cursor = null,
    bool? IncludeChangeState = null
)
{
    internal void Validate()
    {
        _ = ResolvePageSize();
        if (Depth is < 1)
        {
            throw new ProjectTreeRequestException(
                WorkerFailureCategories.ValidationError,
                "depth must be greater than or equal to 1."
            );
        }

        if (Cursor is not null && string.IsNullOrWhiteSpace(Cursor))
        {
            throw new ProjectTreeRequestException(
                WorkerFailureCategories.InvalidCursor,
                "cursor must not be blank when supplied."
            );
        }

        try
        {
            ProjectTreeNodeTypes.Validate(StartSelector);
        }
        catch (ProjectTreeSelectionException exception)
        {
            throw new ProjectTreeRequestException(exception.Category, exception.Message);
        }
    }

    internal int ResolvePageSize()
    {
        var value = PageSize ?? ProjectTreeContract.DefaultPageSize;
        if (value is < ProjectTreeContract.MinimumPageSize or > ProjectTreeContract.MaximumPageSize)
        {
            throw new ProjectTreeRequestException(
                WorkerFailureCategories.ValidationError,
                "pageSize must be between 1 and 200."
            );
        }

        return value;
    }

    internal string? ValidateRepeatedQuery(ProjectTreeQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (StartSelector is not null && !SameSelector(StartSelector, query.StartSelector))
        {
            return WorkerFailureCategories.CursorFilterMismatch;
        }

        if (Depth is not null && Depth != query.Depth)
        {
            return WorkerFailureCategories.CursorFilterMismatch;
        }

        return IncludeChangeState is not null && IncludeChangeState != query.IncludeChangeState
            ? WorkerFailureCategories.CursorFilterMismatch
            : null;
    }

    internal static string CreateQueryHash(ProjectTreeQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return ContentHashRules.Sha256Hex(CanonicalJson.Serialize(query));
    }

    private static bool SameSelector(
        IReadOnlyList<ProjectTreeSelectorSegment> first,
        IReadOnlyList<ProjectTreeSelectorSegment>? second
    )
    {
        if (second is null || first.Count != second.Count)
        {
            return false;
        }

        for (var index = 0; index < first.Count; index++)
        {
            var left = first[index];
            var right = second[index];
            if (
                left is null
                || right is null
                || !string.Equals(left.NodeType, right.NodeType, StringComparison.Ordinal)
                || !string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase)
            )
            {
                return false;
            }
        }

        return true;
    }
}
