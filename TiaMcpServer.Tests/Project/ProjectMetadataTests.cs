using System.Text.Json;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Project;

/// <summary>
/// Contract tests for the extended project-metadata surface of <c>get_project_status</c>: the
/// <see cref="ProjectStatusInfo.Metadata"/> sections, explicit unknown values, and the full
/// metadata round trip over the real IPC pipe via the
/// FakeWorker's <c>status-with-metadata</c> scenario.
/// </summary>
[Collection(RealWorkerProcessCollection.Name)]
public class ProjectMetadataTests
{
    private static readonly JsonSerializerOptions JsonOptions = WorkerJson.ExplicitNullPayload;

    private static JsonElement PayloadFromEnvelope(
        ModelContextProtocol.Protocol.CallToolResult response
    ) => CanonicalToolDocument.Read(response).GetProperty("result").GetProperty("value");

    [Fact]
    public void StatusWithoutMetadata_WritesUnknownValuesAsExplicitNull()
    {
        var status = new ProjectStatusInfo
        {
            IsOpen = true,
            Name = "Ground",
            Path = @"C:\Ground\Ground.ap21",
            Version = "V21",
            Author = "TiaBot",
        };

        var json = JsonSerializer.Serialize(status, JsonOptions);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("metadata").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("isModified").ValueKind);
        Assert.True(root.GetProperty("isOpen").GetBoolean());
        Assert.Equal("Ground", root.GetProperty("name").GetString());
        Assert.Equal(status.Path, root.GetProperty("path").GetString());
        Assert.Equal("V21", root.GetProperty("version").GetString());
        Assert.Equal("TiaBot", root.GetProperty("author").GetString());
    }

    [Fact]
    public void Metadata_SerializesAllSectionsWithCamelCaseWireNames()
    {
        var metadata = new ProjectMetadataInfo
        {
            Copyright = "© ACME",
            Family = "Lines",
            Comment = new ProjectCommentInfo
            {
                Translations = new List<ProjectCommentTranslationInfo>
                {
                    new() { Culture = "en-US", Text = "Ground" },
                    new() { Culture = "pt-BR", Text = "Piso" },
                },
            },
            LanguageSettings = new ProjectLanguageSettingsInfo
            {
                Languages = new List<string> { "en-US", "pt-BR" },
                ActiveLanguages = new List<string> { "en-US" },
                EditingLanguage = "en-US",
                ReferenceLanguage = "de-DE",
            },
            HistoryEntries = new List<ProjectHistoryEntryInfo>
            {
                new() { Text = "created", DateTime = new DateTime(2026, 1, 1) },
            },
            HistoryTruncated = false,
            UsedProducts = new List<ProjectUsedProductInfo>
            {
                new() { Name = "S7-1500", Version = "V4.5" },
            },
            CompilationSettings = new ProjectCompilationSettingsInfo
            {
                IsSimulationDuringBlockCompilationEnabled = true,
                IsVirtualPlcDuringBlockCompilationEnabled = null,
            },
        };

        var json = JsonSerializer.Serialize(
            new ProjectStatusInfo { Metadata = metadata },
            JsonOptions
        );
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var meta = root.GetProperty("metadata");

        Assert.Equal("© ACME", meta.GetProperty("copyright").GetString());
        Assert.Equal("Lines", meta.GetProperty("family").GetString());

        var comment = meta.GetProperty("comment")
            .GetProperty("translations")
            .EnumerateArray()
            .ToArray();
        Assert.Equal(2, comment.Length);
        Assert.Equal("en-US", comment[0].GetProperty("culture").GetString());
        Assert.Equal("Ground", comment[0].GetProperty("text").GetString());

        var language = meta.GetProperty("languageSettings");
        Assert.Equal(
            new[] { "en-US", "pt-BR" },
            language.GetProperty("languages").EnumerateArray().Select(x => x.GetString())
        );
        Assert.Equal(
            new[] { "en-US" },
            language.GetProperty("activeLanguages").EnumerateArray().Select(x => x.GetString())
        );
        Assert.Equal("en-US", language.GetProperty("editingLanguage").GetString());
        Assert.Equal("de-DE", language.GetProperty("referenceLanguage").GetString());

        Assert.Equal(
            "created",
            meta.GetProperty("historyEntries")[0].GetProperty("text").GetString()
        );
        Assert.False(meta.GetProperty("historyTruncated").GetBoolean());

        Assert.Equal(
            "S7-1500",
            meta.GetProperty("usedProducts")[0].GetProperty("name").GetString()
        );

        var compilation = meta.GetProperty("compilationSettings");
        Assert.True(
            compilation.GetProperty("isSimulationDuringBlockCompilationEnabled").GetBoolean()
        );
        // An unavailable service is explicitly unknown, never reported as false.
        Assert.Equal(
            JsonValueKind.Null,
            compilation.GetProperty("isVirtualPlcDuringBlockCompilationEnabled").ValueKind
        );
    }

    [Fact]
    public void Metadata_UnavailableHistory_WritesHistoryAndHistoryTruncatedAsExplicitNull()
    {
        var metadata = new ProjectMetadataInfo
        {
            Copyright = "© ACME",
            HistoryEntries = null,
            HistoryTruncated = null,
        };

        var json = JsonSerializer.Serialize(
            new ProjectStatusInfo { Metadata = metadata },
            JsonOptions
        );
        using var document = JsonDocument.Parse(json);
        var meta = document.RootElement.GetProperty("metadata");

        // Unavailable history stays unknown rather than becoming a fabricated empty list or
        // false completeness flag.
        Assert.Equal(JsonValueKind.Null, meta.GetProperty("historyEntries").ValueKind);
        Assert.Equal(JsonValueKind.Null, meta.GetProperty("historyTruncated").ValueKind);
        Assert.Equal("© ACME", meta.GetProperty("copyright").GetString());
    }

    [Fact]
    public void Metadata_CappedHistory_SerializesHistoryTruncatedTrue()
    {
        var metadata = new ProjectMetadataInfo
        {
            HistoryEntries = new List<ProjectHistoryEntryInfo> { new() { Text = "created" } },
            HistoryTruncated = true,
        };

        var json = JsonSerializer.Serialize(
            new ProjectStatusInfo { Metadata = metadata },
            JsonOptions
        );
        using var document = JsonDocument.Parse(json);
        Assert.True(
            document
                .RootElement.GetProperty("metadata")
                .GetProperty("historyTruncated")
                .GetBoolean()
        );
    }

    [Fact]
    public async Task GetProjectStatus_FullMetadata_RoundTripsOverTheRealIpcPipe()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("status-with-metadata");
        using var client = FakeWorkerClients.Create();

        var response = await ProjectReadTools.GetProjectStatus(client);
        var status = PayloadFromEnvelope(response);
        var metadata = status.GetProperty("metadata");

        Assert.True(status.GetProperty("isOpen").GetBoolean());
        Assert.Equal("Ground", status.GetProperty("name").GetString());

        Assert.Equal("© ACME Controls", metadata.GetProperty("copyright").GetString());
        Assert.Equal("Lines", metadata.GetProperty("family").GetString());

        var comment = metadata
            .GetProperty("comment")
            .GetProperty("translations")
            .EnumerateArray()
            .ToArray();
        Assert.Equal(2, comment.Length);
        Assert.Equal("en-US", comment[0].GetProperty("culture").GetString());
        Assert.Equal("Ground line", comment[0].GetProperty("text").GetString());
        Assert.Equal("pt-BR", comment[1].GetProperty("culture").GetString());

        var language = metadata.GetProperty("languageSettings");
        Assert.Equal(
            new[] { "en-US", "de-DE", "pt-BR" },
            language.GetProperty("languages").EnumerateArray().Select(x => x.GetString())
        );
        Assert.Equal(
            new[] { "en-US", "pt-BR" },
            language.GetProperty("activeLanguages").EnumerateArray().Select(x => x.GetString())
        );
        Assert.Equal("en-US", language.GetProperty("editingLanguage").GetString());
        Assert.Equal("de-DE", language.GetProperty("referenceLanguage").GetString());

        var history = metadata.GetProperty("historyEntries").EnumerateArray().ToArray();
        Assert.Equal(2, history.Length);
        Assert.Equal("Project created", history[0].GetProperty("text").GetString());
        Assert.Equal("Line imported", history[1].GetProperty("text").GetString());
        Assert.False(metadata.GetProperty("historyTruncated").GetBoolean());

        var products = metadata.GetProperty("usedProducts").EnumerateArray().ToArray();
        Assert.Equal(2, products.Length);
        Assert.Equal("S7-1500", products[0].GetProperty("name").GetString());
        Assert.Equal("V4.5", products[0].GetProperty("version").GetString());

        var compilation = metadata.GetProperty("compilationSettings");
        Assert.True(
            compilation.GetProperty("isSimulationDuringBlockCompilationEnabled").GetBoolean()
        );
        Assert.False(
            compilation.GetProperty("isVirtualPlcDuringBlockCompilationEnabled").GetBoolean()
        );
    }
}
