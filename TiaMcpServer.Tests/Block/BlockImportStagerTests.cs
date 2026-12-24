using System.Text;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public sealed class BlockImportStagerTests : IDisposable
{
    // xunit creates one instance per test, so no test can see files another one left behind.
    private readonly string parent;
    private readonly string stagingRoot;

    public BlockImportStagerTests()
    {
        parent = Path.Combine(
            Path.GetTempPath(),
            "tia-mcp-stager-tests-" + Guid.NewGuid().ToString("N")
        );
        stagingRoot = Directory.CreateDirectory(Path.Combine(parent, "staging")).FullName;
    }

    public void Dispose() => Directory.Delete(parent, recursive: true);

    [Fact]
    public void Stage_WritesEveryDocumentExactlyOnceInOrder()
    {
        var bundle = CreateBundle(
            new BlockImportDocument("Main.xml", "Main.xml", "<Main />"),
            new BlockImportDocument("Types.xml", "Types.xml", "<Types />")
        );

        var stagedPaths = BlockImportStager.StageDocuments(stagingRoot, bundle);

        Assert.Equal(
            new[] { Path.Combine(stagingRoot, "Main.xml"), Path.Combine(stagingRoot, "Types.xml") },
            stagedPaths
        );
        Assert.Equal("<Main />", File.ReadAllText(stagedPaths[0]));
        Assert.Equal("<Types />", File.ReadAllText(stagedPaths[1]));
    }

    [Fact]
    public void Stage_PreservesNonAsciiContent()
    {
        // Latin-1, Central European, CJK and a surrogate pair: no single-byte encoding keeps all.
        const string content = "<Main Comment=\"Größe Żółć 温度 \U0001F527\" />";

        var stagedPaths = BlockImportStager.StageDocuments(
            stagingRoot,
            CreateBundle(new BlockImportDocument("Main.xml", "Main.xml", content))
        );

        // Without an XML declaration a reader assumes UTF-8, so the bytes must be UTF-8.
        Assert.Equal(content, File.ReadAllText(Assert.Single(stagedPaths), Encoding.UTF8));
    }

    [Fact]
    public void Stage_ReturnsCanonicalPathsUnderRoot()
    {
        var stagedPaths = BlockImportStager.StageDocuments(
            Path.Combine(stagingRoot, "."),
            CreateBundle(new BlockImportDocument("Main.xml", "Main.xml", "<Main />"))
        );

        var stagedPath = Assert.Single(stagedPaths);
        Assert.Equal(Path.GetFullPath(Path.Combine(stagingRoot, "Main.xml")), stagedPath);
        Assert.Equal(Path.GetFullPath(stagingRoot), Path.GetDirectoryName(stagedPath));
    }

    [Fact]
    public void Stage_RejectsAPathThatEscapesCanonicalRoot()
    {
        var bundle = CreateBundle(
            new BlockImportDocument("Main.xml", "..\\escaped.xml", "<Main />")
        );

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportStager.StageDocuments(stagingRoot, bundle)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Equal(stagingRoot, Assert.Single(Directory.EnumerateFileSystemEntries(parent)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(stagingRoot));
    }

    [Fact]
    public void Stage_RejectsAnExistingDestinationAsValidationError()
    {
        var destination = Path.Combine(stagingRoot, "Main.xml");
        File.WriteAllText(destination, "<Existing />");

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportStager.StageDocuments(
                stagingRoot,
                CreateBundle(new BlockImportDocument("Main.xml", "Main.xml", "<Main />"))
            )
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.Equal("<Existing />", File.ReadAllText(destination));
    }

    [Fact]
    public void Stage_RejectsAReusedRootWithAnUndeclaredFileBeforeWritingDocuments()
    {
        File.WriteAllText(Path.Combine(stagingRoot, "undeclared.xml"), "<Undeclared />");
        var bundle = CreateBundle(
            new BlockImportDocument("Main.xml", "Main.xml", "<Main />"),
            new BlockImportDocument("Types.xml", "Types.xml", "<Types />")
        );

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportStager.StageDocuments(stagingRoot, bundle)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.False(File.Exists(Path.Combine(stagingRoot, "Main.xml")));
        Assert.False(File.Exists(Path.Combine(stagingRoot, "Types.xml")));
    }

    [Fact]
    public void Stage_RejectsAReusedRootWithAnUndeclaredSubdirectoryBeforeWritingDocuments()
    {
        Directory.CreateDirectory(Path.Combine(stagingRoot, "undeclared"));
        var bundle = CreateBundle(
            new BlockImportDocument("Main.xml", "Main.xml", "<Main />"),
            new BlockImportDocument("Types.xml", "Types.xml", "<Types />")
        );

        var exception = Assert.Throws<WorkerOperationException>(() =>
            BlockImportStager.StageDocuments(stagingRoot, bundle)
        );

        Assert.Equal(WorkerFailureCategories.ValidationError, exception.FailureCategory);
        Assert.False(File.Exists(Path.Combine(stagingRoot, "Main.xml")));
        Assert.False(File.Exists(Path.Combine(stagingRoot, "Types.xml")));
    }

    [Fact]
    public void Stage_DoesNotCreateUndeclaredFiles()
    {
        var bundle = CreateBundle(
            new BlockImportDocument("Main.xml", "Main.xml", "<Main />"),
            new BlockImportDocument("Types.xml", "Types.xml", "<Types />")
        );

        BlockImportStager.StageDocuments(stagingRoot, bundle);

        Assert.Equal(
            new[] { "Main.xml", "Types.xml" },
            Directory
                .EnumerateFiles(stagingRoot)
                .Select(Path.GetFileName)
                .OrderBy(fileName => fileName)
        );
    }

    private static ParsedBlockImportBundle CreateBundle(params BlockImportDocument[] documents)
    {
        return new ParsedBlockImportBundle(documents[0].LogicalName, documents);
    }
}
