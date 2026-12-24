using System.Text.Json;
using TiaMcpServer.Contracts.CrossReferences;
using TiaMcpServer.Contracts.Json;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class CrossReferenceInfoTests
{
    private static readonly JsonSerializerOptions JsonOptions = WorkerJson.ExplicitNullPayload;

    [Fact]
    public void ReportWritesExplicitNulls()
    {
        var json = JsonSerializer.Serialize(
            new CrossReferenceReport
            {
                Sources =
                {
                    new CrossReferenceSourceInfo
                    {
                        References =
                        {
                            new CrossReferenceTargetInfo
                            {
                                Locations = { new CrossReferenceLocationInfo() },
                            },
                        },
                    },
                },
            },
            JsonOptions
        );

        Assert.Contains("\"member\":null", json);
        Assert.Contains("\"referencedAs\":null", json);
        Assert.Contains("\"omittedSourceCount\":0", json);
    }

    [Fact]
    public void MemberKindsAreTheExactNamesTheToolAccepts()
    {
        Assert.Equal(
            new[] { "Tag", "SystemConstant", "UserConstant" },
            CrossReferenceMemberKinds.All
        );
    }

    [Fact]
    public void NullOrEmptyFilterDefaultsToObjectsWithReferences()
    {
        Assert.True(
            CrossReferenceFilterNames.TryNormalize(null, out var nullFilter, out var nullError)
        );
        Assert.True(
            CrossReferenceFilterNames.TryNormalize(" ", out var emptyFilter, out var emptyError)
        );

        Assert.Equal(CrossReferenceFilterNames.ObjectsWithReferences, nullFilter);
        Assert.Equal(CrossReferenceFilterNames.ObjectsWithReferences, emptyFilter);
        Assert.Null(nullError);
        Assert.Null(emptyError);
    }

    [Fact]
    public void ValidFilterNamesParseCaseInsensitively()
    {
        Assert.True(
            CrossReferenceFilterNames.TryNormalize("unusedobjects", out var filter, out var error)
        );

        Assert.Equal(CrossReferenceFilterNames.UnusedObjects, filter);
        Assert.Null(error);
    }

    [Fact]
    public void InvalidFilterReturnsAllowedValues()
    {
        Assert.False(
            CrossReferenceFilterNames.TryNormalize("BlocksOnly", out var filter, out var error)
        );

        Assert.Equal(string.Empty, filter);
        Assert.NotNull(error);
        Assert.Contains("BlocksOnly", error);
        foreach (var allowed in CrossReferenceFilterNames.Allowed)
            Assert.Contains(allowed, error);
    }
}
