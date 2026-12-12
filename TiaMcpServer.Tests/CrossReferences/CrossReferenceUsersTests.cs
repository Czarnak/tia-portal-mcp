using TiaMcpServer.Contracts.CrossReferences;
using TiaMcpServer.CrossReferences;
using Xunit;

namespace TiaMcpServer.Tests.CrossReferences;

public class CrossReferenceUsersTests
{
    [Fact]
    public void Collect_CountsOnlyListedReferenceTypes()
    {
        var report = Report(
            new()
            {
                References =
                [
                    Reference("Upstream", "PlcTag", "Uses"),
                    Reference("Screen", "HmiScreen", "UsedBy"),
                ],
            }
        );

        var (users, complete) = CrossReferenceUsers.Collect(
            report,
            CrossReferenceUsers.HmiTagUsers,
            includeChildSources: true
        );

        Assert.True(complete);
        Assert.Equal("Screen", Assert.Single(users).Name);
    }

    [Fact]
    public void Collect_AllTypes_P8Shape()
    {
        var report = Report(
            new()
            {
                References =
                [
                    Reference("Consumer", "FB", "UsedBy"),
                    Reference("Values", "DB", "TypeInstance"),
                    Reference("Composite", "UDT", "TypeInstance"),
                ],
            }
        );

        var (users, complete) = CrossReferenceUsers.Collect(
            report,
            referenceTypes: null,
            includeChildSources: false
        );

        Assert.True(complete);
        Assert.Collection(
            users,
            user => AssertUser(user, "Consumer", "FB", "UsedBy"),
            user => AssertUser(user, "Values", "DB", "TypeInstance"),
            user => AssertUser(user, "Composite", "UDT", "TypeInstance")
        );
    }

    [Fact]
    public void Collect_AllTypes_CountsUnlistedReferenceType()
    {
        var report = Report(
            new() { References = [Reference("Consumer", "FC", "Undefined", "Assigns", "Assigns")] }
        );

        var (users, _) = CrossReferenceUsers.Collect(
            report,
            referenceTypes: null,
            includeChildSources: false
        );

        AssertUser(Assert.Single(users), "Consumer", "FC", "Assigns", "Undefined");
    }

    [Fact]
    public void Collect_WithoutChildSources_IgnoresChildReferences()
    {
        var (users, _) = CrossReferenceUsers.Collect(
            ReportWithChildren(),
            referenceTypes: null,
            includeChildSources: false
        );

        Assert.Equal("ParentUser", Assert.Single(users).Name);
    }

    [Fact]
    public void Collect_WithChildSources_Descends()
    {
        var (users, _) = CrossReferenceUsers.Collect(
            ReportWithChildren(),
            CrossReferenceUsers.HmiTagUsers,
            includeChildSources: true
        );

        Assert.Equal(
            new[] { "ParentUser", "ChildUser", "GrandchildUser" },
            users.Select(u => u.Name)
        );
    }

    [Theory]
    [InlineData(false, 0, 1)]
    [InlineData(true, 1, 1)]
    [InlineData(true, 0, 0)]
    public void Collect_IncompleteCounters_ReportIncomplete(
        bool isComplete,
        int omittedSources,
        int successfulQueries
    )
    {
        var report = Report(new());
        report.IsComplete = isComplete;
        report.OmittedSourceCount = omittedSources;
        report.SuccessfulOwnerQueryCount = successfulQueries;

        var (_, complete) = CrossReferenceUsers.Collect(
            report,
            referenceTypes: null,
            includeChildSources: false
        );

        Assert.False(complete);
    }

    private static CrossReferenceReport ReportWithChildren() =>
        Report(
            new()
            {
                References = [Reference("ParentUser", "FB", "UsedBy")],
                Children =
                [
                    new()
                    {
                        References = [Reference("ChildUser", "DB", "UsedBy")],
                        Children =
                        [
                            new() { References = [Reference("GrandchildUser", "FC", "UsedBy")] },
                        ],
                    },
                ],
            }
        );

    private static CrossReferenceReport Report(CrossReferenceSourceInfo source) =>
        new()
        {
            IsComplete = true,
            OwnerQueryCount = 1,
            SuccessfulOwnerQueryCount = 1,
            Sources = [source],
        };

    private static CrossReferenceTargetInfo Reference(
        string name,
        string typeName,
        params string[] referenceTypes
    ) =>
        new()
        {
            Name = name,
            TypeName = typeName,
            Path = $"/Users/{name}",
            Locations = referenceTypes
                .Select(referenceType => new CrossReferenceLocationInfo
                {
                    ReferenceType = referenceType,
                })
                .ToList(),
        };

    private static void AssertUser(
        CrossReferenceUser user,
        string name,
        string typeName,
        params string[] referenceTypes
    )
    {
        Assert.Equal(name, user.Name);
        Assert.Equal(typeName, user.TypeName);
        Assert.Equal($"/Users/{name}", user.Path);
        Assert.Equal(referenceTypes, user.ReferenceTypes);
    }
}
