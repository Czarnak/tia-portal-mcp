using TiaMcpServer.Contracts.Project;
using Xunit;

namespace TiaMcpServer.Tests.Project;

public class ArchiveModeNamesTests
{
    private const string V21Project = @"C:\Projects\Line.ap21";

    [Fact]
    public void EmptyArchiveModeDefaultsToCompressed()
    {
        Assert.True(ArchiveModeNames.TryNormalize(null, out var normalized, out var error));

        Assert.Equal(ArchiveModeNames.Compressed, normalized);
        Assert.Null(error);
    }

    [Fact]
    public void ArchiveModeNormalizesIgnoringCase()
    {
        Assert.True(
            ArchiveModeNames.TryNormalize(
                "discardrestorabledata",
                out var normalized,
                out var error
            )
        );

        Assert.Equal(ArchiveModeNames.DiscardRestorableData, normalized);
        Assert.Null(error);
    }

    [Fact]
    public void InvalidArchiveModeReturnsError()
    {
        Assert.False(ArchiveModeNames.TryNormalize("Zip", out _, out var error));

        Assert.Contains("Invalid archive mode", error);
    }

    [Theory]
    [InlineData(ArchiveModeNames.Compressed)]
    [InlineData(ArchiveModeNames.DiscardRestorableDataAndCompressed)]
    public void EnsureArchiveExtension_AppendsZap21ForCompressedModes(string mode)
    {
        var result = ArchiveModeNames.EnsureArchiveExtension("MyBackup", mode, V21Project);

        Assert.Equal("MyBackup.zap21", result);
    }

    [Theory]
    [InlineData(ArchiveModeNames.None)]
    [InlineData(ArchiveModeNames.DiscardRestorableData)]
    public void EnsureArchiveExtension_LeavesNameUnchangedForFolderBasedModes(string mode)
    {
        var result = ArchiveModeNames.EnsureArchiveExtension("MyBackup", mode, V21Project);

        Assert.Equal("MyBackup", result);
    }

    [Fact]
    public void EnsureArchiveExtension_DoesNotDuplicateAnExistingExtension()
    {
        var result = ArchiveModeNames.EnsureArchiveExtension(
            "MyBackup.zap21",
            ArchiveModeNames.Compressed,
            V21Project
        );

        Assert.Equal("MyBackup.zap21", result);
    }

    [Fact]
    public void EnsureArchiveExtension_ExtensionMatchIsCaseInsensitive()
    {
        var result = ArchiveModeNames.EnsureArchiveExtension(
            "MyBackup.ZAP21",
            ArchiveModeNames.Compressed,
            V21Project
        );

        Assert.Equal("MyBackup.ZAP21", result);
    }

    [Theory]
    [InlineData("MyBackup.zap2")]
    [InlineData("MyBackup.zap21x")]
    [InlineData("MyBackupzap21")]
    public void EnsureArchiveExtension_DoesNotTreatANearMissSuffixAsAlreadyPresent(
        string archiveName
    )
    {
        var result = ArchiveModeNames.EnsureArchiveExtension(
            archiveName,
            ArchiveModeNames.Compressed,
            V21Project
        );

        Assert.Equal(archiveName + ".zap21", result);
    }

    [Fact]
    public void EnsureArchiveExtension_EmptyNameYieldsBareExtension()
    {
        var result = ArchiveModeNames.EnsureArchiveExtension(
            string.Empty,
            ArchiveModeNames.Compressed,
            V21Project
        );

        Assert.Equal(".zap21", result);
    }

    [Fact]
    public void EnsureArchiveExtension_TrailingDotProducesADoubleDot()
    {
        // Documents current behavior rather than prescribing it: a name ending in "." is an
        // unusual input RequireName does not reject upstream, and this method does no trimming.
        var result = ArchiveModeNames.EnsureArchiveExtension(
            "MyBackup.",
            ArchiveModeNames.Compressed,
            V21Project
        );

        Assert.Equal("MyBackup..zap21", result);
    }

    [Fact]
    public void TryNormalizeThenEnsureArchiveExtension_MirrorsTheRealCallPath()
    {
        Assert.True(ArchiveModeNames.TryNormalize("compressed", out var normalizedMode, out _));

        var result = ArchiveModeNames.EnsureArchiveExtension(
            "MyBackup",
            normalizedMode,
            V21Project
        );

        Assert.Equal("MyBackup.zap21", result);
    }

    [Theory]
    [InlineData("Backup", "Line.ap21_1", "Backup.zap21_1")]
    [InlineData("Backup", "Line.AP21_1", "Backup.zap21_1")]
    [InlineData("Backup", "Local.amc21_1", "Backup.zap21_1")]
    [InlineData("Backup", "Local.amc21", "Backup.zap21")]
    [InlineData("Backup", null, "Backup.zap21")]
    [InlineData("Backup.ZAP21_1", "Line.ap21_1", "Backup.ZAP21_1")]
    // The other version's archive suffix is replaced, never stacked.
    [InlineData("Backup.zap21", "Line.ap21_1", "Backup.zap21_1")]
    [InlineData("Backup.zap21_1", "Line.ap21", "Backup.zap21")]
    [InlineData("Backup.zap21_2", "Line.ap21_1", "Backup.zap21_2.zap21_1")]
    public void EnsureArchiveExtension_FollowsTheSourceProjectVersion(
        string name,
        string? project,
        string expected
    )
    {
        var projectPath = project is null ? null : @"C:\Projects\" + project;
        foreach (
            var mode in new[]
            {
                ArchiveModeNames.Compressed,
                ArchiveModeNames.DiscardRestorableDataAndCompressed,
            }
        )
            Assert.Equal(
                expected,
                ArchiveModeNames.EnsureArchiveExtension(name, mode, projectPath)
            );
        foreach (
            var mode in new[] { ArchiveModeNames.None, ArchiveModeNames.DiscardRestorableData }
        )
            Assert.Equal(name, ArchiveModeNames.EnsureArchiveExtension(name, mode, projectPath));
    }
}
