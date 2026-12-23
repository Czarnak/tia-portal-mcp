using TiaMcpServer.Contracts.Project;
using Xunit;

namespace TiaMcpServer.Tests.Project;

public sealed class TiaFileExtensionsTests
{
    private static readonly string[] Kinds = { "ap", "amc", "als", "al", "zal" };

    private static bool Is(string kind, string? path) =>
        kind switch
        {
            "ap" => TiaFileExtensions.IsProject(path),
            "amc" => TiaFileExtensions.IsMultiuserProject(path),
            "als" => TiaFileExtensions.IsLocalSession(path),
            "al" => TiaFileExtensions.IsGlobalLibrary(path),
            "zal" => TiaFileExtensions.IsLibraryArchive(path),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    public static IEnumerable<object[]> KindNames => Kinds.Select(kind => new object[] { kind });

    [Theory]
    [MemberData(nameof(KindNames))]
    public void EachKind_AcceptsExactlyItsV21AndV21_1Extensions(string kind)
    {
        foreach (var version in new[] { "21", "21_1" })
        {
            var path = $@"C:\Projects\Line.{kind}{version}";
            Assert.True(Is(kind, path));
            Assert.True(Is(kind, path.ToUpperInvariant()));
            Assert.True(Is(kind, $"/tmp/Line.{kind}{version}"));
            Assert.All(Kinds.Where(other => other != kind), other => Assert.False(Is(other, path)));
        }
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public void EachKind_RejectsOtherVersionsAndNearMisses(string kind)
    {
        foreach (
            var suffix in new[]
            {
                "20",
                "21_2",
                "211",
                "22",
                "21_",
                "21_11",
                "21-1",
                // A trailing dot or space is part of the name, as it was before V21.1 support.
                "21.",
                "21 ",
                "21_1.",
                "21_1 ",
                @"21_1\",
            }
        )
            Assert.False(Is(kind, $@"C:\Projects\Line.{kind}{suffix}"), suffix);
        Assert.False(Is(kind, null));
        Assert.False(Is(kind, string.Empty));
        Assert.False(Is(kind, $@"C:\Projects\Line{kind}21_1"));
    }

    [Theory]
    [InlineData("Backup", "Library.al21", "Backup.zal21")]
    [InlineData("Backup", "Library.al21_1", "Backup.zal21_1")]
    [InlineData("Backup", null, "Backup.zal21")]
    [InlineData("Backup.zal21", "Library.al21", "Backup.zal21")]
    [InlineData("Backup.ZAL21", "Library.al21", "Backup.ZAL21")]
    [InlineData("Backup.ZAL21_1", "Library.AL21_1", "Backup.ZAL21_1")]
    [InlineData("Backup.zal21", "Library.al21_1", "Backup.zal21_1")]
    [InlineData("Backup.zal21_1", "Library.al21", "Backup.zal21")]
    [InlineData("Backup.zal21x", "Library.al21", "Backup.zal21x.zal21")]
    [InlineData("Backup.zap21", "Library.al21_1", "Backup.zap21.zal21_1")]
    public void EnsureLibraryArchiveExtension_FollowsTheLibraryFile(
        string name,
        string? library,
        string expected
    ) =>
        Assert.Equal(
            expected,
            TiaFileExtensions.EnsureLibraryArchiveExtension(
                name,
                library is null ? null : @"C:\Libraries\" + library
            )
        );
}
