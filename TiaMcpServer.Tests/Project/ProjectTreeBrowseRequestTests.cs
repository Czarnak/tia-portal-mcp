using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.ProjectTree;
using Xunit;

namespace TiaMcpServer.Tests.Project;

public class ProjectTreeBrowseRequestTests
{
    private static readonly string ProjectPath = ProjectPathNormalization.Canonicalize(
        @"C:\Projects\Sample.ap21"
    )!;

    [Fact]
    public void ResolvePageSize_UsesDefaultAndAcceptsInclusiveBounds()
    {
        Assert.Equal(100, new ProjectTreeBrowseRequest().ResolvePageSize());
        Assert.Equal(1, new ProjectTreeBrowseRequest(PageSize: 1).ResolvePageSize());
        Assert.Equal(200, new ProjectTreeBrowseRequest(PageSize: 200).ResolvePageSize());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public void ResolvePageSize_RejectsValuesOutsideTheInclusiveRange(int pageSize)
    {
        var error = Assert.Throws<ProjectTreeRequestException>(() =>
            new ProjectTreeBrowseRequest(PageSize: pageSize).ResolvePageSize()
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, error.Category);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_RejectsNonPositiveDepth(int depth)
    {
        var error = Assert.Throws<ProjectTreeRequestException>(() =>
            new ProjectTreeBrowseRequest(Depth: depth).Validate()
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, error.Category);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public void Validate_RejectsPresentButBlankCursor(string cursor)
    {
        var error = Assert.Throws<ProjectTreeRequestException>(() =>
            new ProjectTreeBrowseRequest(Cursor: cursor).Validate()
        );

        Assert.Equal(WorkerFailureCategories.InvalidCursor, error.Category);
    }

    [Fact]
    public void ValidateRepeatedQuery_AllowsEquivalentSelectorNameCasing()
    {
        var query = new ProjectTreeQuery(
            ProjectPath,
            Selector(("Device", "PLC_1")),
            Depth: 2,
            IncludeChangeState: false
        );

        var error = new ProjectTreeBrowseRequest(
            Selector(("Device", "plc_1")),
            Depth: 2
        ).ValidateRepeatedQuery(query);

        Assert.Null(error);
    }

    [Fact]
    public void ValidateRepeatedQuery_RequiresExactNodeTypeAndDepth()
    {
        var query = new ProjectTreeQuery(
            ProjectPath,
            Selector(("Device", "PLC_1")),
            Depth: 2,
            IncludeChangeState: false
        );

        var nodeTypeError = new ProjectTreeBrowseRequest(
            StartSelector: Selector(("device", "PLC_1"))
        ).ValidateRepeatedQuery(query);
        var depthError = new ProjectTreeBrowseRequest(Depth: 3).ValidateRepeatedQuery(query);

        Assert.Equal(WorkerFailureCategories.CursorFilterMismatch, nodeTypeError);
        Assert.Equal(WorkerFailureCategories.CursorFilterMismatch, depthError);
    }

    [Fact]
    public void ValidateRepeatedQuery_RequiresTheSameChangeStateOptionWhenRepeated()
    {
        var query = new ProjectTreeQuery(ProjectPath, null, null, IncludeChangeState: true);

        Assert.Null(new ProjectTreeBrowseRequest().ValidateRepeatedQuery(query));
        Assert.Null(
            new ProjectTreeBrowseRequest(IncludeChangeState: true).ValidateRepeatedQuery(query)
        );
        Assert.Equal(
            WorkerFailureCategories.CursorFilterMismatch,
            new ProjectTreeBrowseRequest(IncludeChangeState: false).ValidateRepeatedQuery(query)
        );
    }

    [Fact]
    public void CreateQueryHash_BindsChangeStateOption()
    {
        var query = new ProjectTreeQuery(ProjectPath, null, null, IncludeChangeState: false);

        Assert.NotEqual(
            ProjectTreeBrowseRequest.CreateQueryHash(query),
            ProjectTreeBrowseRequest.CreateQueryHash(query with { IncludeChangeState = true })
        );
    }

    [Fact]
    public void CreateQueryHash_ExcludesPageSizeButBindsQueryFields()
    {
        var query = new ProjectTreeQuery(
            ProjectPath,
            Selector(("Device", "PLC_1")),
            Depth: 2,
            IncludeChangeState: false
        );

        var first = ProjectTreeBrowseRequest.CreateQueryHash(query);
        var second = ProjectTreeBrowseRequest.CreateQueryHash(query);
        var changedDepth = ProjectTreeBrowseRequest.CreateQueryHash(query with { Depth = 3 });

        Assert.Equal(first, second);
        Assert.NotEqual(first, changedDepth);
        Assert.Equal("f7d448c8ecfd71810a7385d15b34becc7b598bdc55ca1344a07b48713a410ccf", first);
        Assert.Equal(
            first,
            ProjectTreeBrowseRequest.CreateQueryHash(
                new ProjectTreeQuery(
                    ProjectPath,
                    Selector(("Device", "PLC_1")),
                    Depth: 2,
                    IncludeChangeState: false
                )
            )
        );
    }

    [Fact]
    public void CreateQueryHash_PreservesCanonicalNullFields()
    {
        var query = new ProjectTreeQuery(
            @"C:\Projects\Sample.ap21",
            null,
            null,
            IncludeChangeState: false
        );

        Assert.Equal(
            "7a5337f49185288db957f5e421fcc98952cdbf298a4f5a1a3f06bf9bf68e5f10",
            ProjectTreeBrowseRequest.CreateQueryHash(query)
        );
    }

    private static IReadOnlyList<ProjectTreeSelectorSegment> Selector(
        params (string Type, string Name)[] segments
    ) =>
        segments
            .Select(segment => new ProjectTreeSelectorSegment
            {
                NodeType = segment.Type,
                Name = segment.Name,
            })
            .ToArray();
}
