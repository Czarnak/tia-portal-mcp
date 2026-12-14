using TiaMcpServer.Contracts.Block;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockImportRoutingTests
{
    private static ParsedBlockImportBundle Bundle(params (string Name, string Content)[] documents)
    {
        var list = new List<BlockImportDocument>();
        foreach (var (name, content) in documents)
        {
            list.Add(new BlockImportDocument(name, name, content));
        }

        return new ParsedBlockImportBundle(list[0].LogicalName, list);
    }

    [Fact]
    public void A_bundle_containing_simatic_ml_xml_routes_to_the_simatic_ml_importer()
    {
        var bundle = Bundle(("Main.xml", "<Document />"), ("Main.s7dcl", "BLOCK\r\n"));

        Assert.Equal(BlockImportRoute.SimaticMl, BlockImportRouting.SelectRoute(bundle));
        Assert.Equal(
            "Main.xml",
            BlockImportRouting.SelectAuthoritativeDocument(bundle).LogicalName
        );
    }

    [Fact]
    public void A_bundle_without_xml_routes_to_the_documents_importer()
    {
        var bundle = Bundle(("Main.s7dcl", "BLOCK\r\n"));

        Assert.Equal(BlockImportRoute.SimaticSd, BlockImportRouting.SelectRoute(bundle));
    }

    [Fact]
    public void The_documents_route_uses_an_extension_less_base_name()
    {
        var bundle = Bundle(("Main.s7dcl", "BLOCK\r\n"), ("Main.s7res", "res"));

        Assert.Equal("Main", BlockImportRouting.SimaticSdBaseName(bundle));
    }

    [Fact]
    public void Editing_a_non_authoritative_document_is_rejected()
    {
        var submitted = Bundle(("Main.xml", "<Document />"), ("Main.s7dcl", "EDITED\r\n"));
        var current = Bundle(("Main.xml", "<Document />"), ("Main.s7dcl", "BLOCK\r\n"));

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportRouting.EnsureOnlyAuthoritativeDocumentChanged(
                submitted,
                current,
                "Main.xml"
            )
        );

        Assert.Equal(BlockImportRouting.CompanionDocumentChangedRefusal, exception.Message);
    }

    [Fact]
    public void Editing_the_authoritative_document_is_allowed()
    {
        var submitted = Bundle(
            ("Main.xml", "<Document>edited</Document>"),
            ("Main.s7dcl", "BLOCK\r\n")
        );
        var current = Bundle(("Main.xml", "<Document />"), ("Main.s7dcl", "BLOCK\r\n"));

        BlockImportRouting.EnsureOnlyAuthoritativeDocumentChanged(submitted, current, "Main.xml");
    }

    [Fact]
    public void CompanionCheckFromExportTextAcceptsUnchangedCompanions()
    {
        var submitted = Bundle(("B.xml", "new"), ("B.s7dcl", "d"));
        var currentExport = BlockBundleText.Compose(
            new[]
            {
                new BlockImportDocument("B.xml", "B.xml", "old"),
                new BlockImportDocument("B.s7dcl", "B.s7dcl", "d"),
            }
        );

        BlockImportRouting.EnsureOnlyAuthoritativeDocumentChanged(
            submitted,
            currentExport,
            "B.xml"
        );
    }

    [Fact]
    public void CompanionCheckFromExportTextRefusesEditedCompanion()
    {
        var submitted = Bundle(("B.xml", "new"), ("B.s7dcl", "d"));
        var currentExport = BlockBundleText.Compose(
            new[]
            {
                new BlockImportDocument("B.xml", "B.xml", "old"),
                new BlockImportDocument("B.s7dcl", "B.s7dcl", "other"),
            }
        );

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportRouting.EnsureOnlyAuthoritativeDocumentChanged(
                submitted,
                currentExport,
                "B.xml"
            )
        );

        Assert.Equal(
            TiaMcpServer.Contracts.Worker.WorkerFailureCategories.ValidationError,
            exception.FailureCategory
        );
        Assert.Equal(BlockImportRouting.CompanionDocumentChangedRefusal, exception.Message);
    }
}
