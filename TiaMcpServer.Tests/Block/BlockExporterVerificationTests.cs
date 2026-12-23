using TiaMcpServer.OpennessWorker.Openness.Block;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockExporterVerificationTests
{
    [Fact]
    public void VerifyPrimaryDocument_ExportsDeclaredPrimaryWhenResolvedNameDiffers()
    {
        string? exportedDocumentName = null;

        var evidence = BlockExporter.VerifyPrimaryDocument(
            resolvedTargetDocumentName: "ResolvedTarget.xml",
            primaryDocumentName: "DeclaredPrimary.xml",
            exportDocuments: (_, documentName) =>
            {
                exportedDocumentName = documentName;
                return true;
            }
        );

        Assert.Equal("ResolvedTarget.xml", exportedDocumentName);
        Assert.True(evidence.ReExportSucceeded);
    }

    [Fact]
    public void Re_export_uses_the_resolved_base_name_not_the_declared_document_name()
    {
        string? observedName = null;

        var evidence = BlockExporter.VerifyPrimaryDocument(
            resolvedTargetDocumentName: "Main",
            primaryDocumentName: "Main.xml",
            exportDocuments: (directory, name) =>
            {
                observedName = name;
                return true;
            },
            cleanupDirectory: _ => { }
        );

        Assert.Equal("Main", observedName);
        Assert.True(evidence.ReExportSucceeded);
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
}
