using Siemens.Engineering;
using TiaMcpServer.OpennessWorker.Openness.Block;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockExporterVerificationTests
{
    [Fact]
    public void Re_export_uses_the_resolved_base_name_and_removes_its_staging_directory()
    {
        string? observedName = null;
        string? stagingDirectory = null;

        var evidence = BlockExporter.VerifyPrimaryDocument(
            resolvedTargetDocumentName: "Main",
            primaryDocumentName: "Declared.xml",
            exportDocuments: (directory, name) =>
            {
                observedName = name;
                stagingDirectory = WriteStagedDocument(directory);
                return true;
            }
        );

        Assert.Equal("Main", observedName);
        Assert.True(evidence.ReExportSucceeded);
        Assert.Empty(evidence.Warnings);
        Assert.False(Directory.Exists(stagingDirectory));
    }

    [Theory]
    [InlineData("package")]
    [InlineData("packageWithFallback")]
    [InlineData("fallback")]
    public void Portal_loss_during_the_re_export_propagates_after_cleanup(string stage)
    {
        var loss = new NonRecoverableException("Portal lost");
        string? stagingDirectory = null;
        var fallbacks = 0;

        var thrown = Record.Exception(() =>
            BlockExporter.VerifyPrimaryDocument(
                resolvedTargetDocumentName: "Main",
                primaryDocumentName: "Main.xml",
                exportDocuments: (directory, _) =>
                {
                    stagingDirectory = WriteStagedDocument(directory);
                    return stage == "fallback" ? false : throw loss;
                },
                exportXml: stage == "package"
                    ? null
                    : (_, _) =>
                    {
                        fallbacks++;
                        return stage == "fallback" ? throw loss : true;
                    }
            )
        );

        Assert.Same(loss, thrown);
        Assert.Equal(stage == "fallback" ? 1 : 0, fallbacks);
        Assert.NotNull(stagingDirectory);
        Assert.False(Directory.Exists(stagingDirectory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VerifyPrimaryDocument_CleanupFailureAddsCappedWarningWithoutChangingResult(
        bool reExportSucceeded
    )
    {
        var cleanupFailure = new string('x', 600);

        var evidence = BlockExporter.VerifyPrimaryDocument(
            resolvedTargetDocumentName: "ResolvedTarget.xml",
            primaryDocumentName: "DeclaredPrimary.xml",
            exportDocuments: (_, _) => reExportSucceeded,
            cleanupDirectory: path =>
            {
                Directory.Delete(path, recursive: true);
                throw new IOException(cleanupFailure);
            }
        );

        Assert.Equal(reExportSucceeded, evidence.ReExportSucceeded);
        var warning = Assert.Single(evidence.Warnings);
        Assert.StartsWith("Block update verification cleanup failed: ", warning);
        Assert.Equal(512, warning.Length);
    }

    [Fact]
    public void Refused_document_package_falls_back_to_the_simatic_ml_export()
    {
        // GRAPH blocks and S7-300/S7-400 CPUs refuse ExportAsDocuments while Export succeeds.
        string? fallbackName = null;

        var evidence = BlockExporter.VerifyPrimaryDocument(
            resolvedTargetDocumentName: "Sequence",
            primaryDocumentName: "Sequence.xml",
            exportDocuments: (_, _) => throw new InvalidOperationException("not exportable"),
            exportXml: (_, name) =>
            {
                fallbackName = name;
                return true;
            }
        );

        Assert.Equal("Sequence", fallbackName);
        Assert.True(evidence.ReExportSucceeded);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void Simatic_ml_export_runs_only_when_the_document_package_is_unavailable(
        bool packageExported,
        int expectedFallbacks
    )
    {
        var fallbacks = 0;

        var evidence = BlockExporter.VerifyPrimaryDocument(
            resolvedTargetDocumentName: "Main",
            primaryDocumentName: "Main.xml",
            exportDocuments: (_, _) => packageExported,
            exportXml: (_, _) =>
            {
                fallbacks++;
                return true;
            }
        );

        Assert.Equal(expectedFallbacks, fallbacks);
        Assert.True(evidence.ReExportSucceeded);
    }

    [Fact]
    public void Verification_fails_when_neither_export_succeeds()
    {
        var evidence = BlockExporter.VerifyPrimaryDocument(
            resolvedTargetDocumentName: "Main",
            primaryDocumentName: "Main.xml",
            exportDocuments: (_, _) => throw new InvalidOperationException("package"),
            exportXml: (_, _) => throw new InvalidOperationException("xml")
        );

        Assert.False(evidence.ReExportSucceeded);
    }

    // A nested file proves that the default cleanup removes the whole staging tree.
    private static string WriteStagedDocument(DirectoryInfo directory)
    {
        Assert.True(Directory.Exists(directory.FullName));
        var nested = directory.CreateSubdirectory("nested");
        File.WriteAllText(Path.Combine(nested.FullName, "Main.xml"), "<Document />");
        return directory.FullName;
    }
}
