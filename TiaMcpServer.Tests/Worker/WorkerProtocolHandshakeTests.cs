using System.Text;
using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class WorkerProtocolHandshakeTests
{
    [Fact]
    public void ProtocolRequiresPortalSelectionCapabilities()
    {
        Assert.Contains("portal-process-listing-v1", WorkerProtocol.RequiredCapabilities);
        Assert.Contains("portal-project-selection-v1", WorkerProtocol.RequiredCapabilities);
    }

    [Fact]
    public void ProtocolRequiresTypedProjectTreeCapability()
    {
        Assert.Equal("project-tree-v3", WorkerProtocol.Version);
        Assert.Contains("typed-project-tree-selector", WorkerProtocol.RequiredCapabilities);
    }

    [Fact]
    public void ProtocolRequiresTypedImportOutcomeCapabilities()
    {
        Assert.Contains("typed-block-import-outcome-v1", WorkerProtocol.RequiredCapabilities);
        Assert.Contains("typed-type-import-outcome-v1", WorkerProtocol.RequiredCapabilities);
    }

    [Fact]
    public async Task CurrentFakeWorker_CompletesHelloBeforeFirstEngineeringRequest()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var transport = new PersistentWorkerTransport(
            FakeWorkerLocator.Locate(),
            requestTimeout: TimeSpan.FromSeconds(5)
        );

        var response = await transport.SendAsync(
            new WorkerRequest { Method = "get_project_status", ProjectPath = "ok" }
        );

        Assert.True(response.Success, response.Error);
        // FakeWorker excludes hello from its engineering sequence. seq=1 therefore proves the
        // first real request ran successfully after, rather than in place of, the handshake.
        Assert.Equal("{\"seq\":1}", response.Payload);
        Assert.NotNull(response.SessionIdentity);
    }

    [Theory]
    [InlineData("missing-hello-contract")]
    [InlineData("wrong-protocol-version")]
    [InlineData("missing-block-import-outcome-capability")]
    [InlineData("missing-type-import-outcome-capability")]
    [InlineData("missing-plc-write-execution-evidence-capability")]
    [InlineData("missing-plc-tag-comments-capability")]
    [InlineData("missing-network-write-execution-evidence-capability")]
    [InlineData("missing-hmi-write-execution-evidence-capability")]
    [InlineData("missing-portal-selection-capabilities")]
    public async Task LegacyWorker_HandshakeFailsBeforeOriginalEngineeringMethodIsSent(
        string legacyMode
    )
    {
        var tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tia-worker-handshake-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(tempDirectory);
        var requestLogPath = Path.Combine(tempDirectory, "requests.ndjson");

        try
        {
            var helloResponse = legacyMode switch
            {
                "missing-hello-contract" => JsonSerializer.Serialize(
                    new { success = true, payload = "{}" }
                ),
                "wrong-protocol-version" => JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        payload = "{}",
                        protocolVersion = "legacy-project-binding-v0",
                        capabilities = WorkerProtocol.RequiredCapabilities,
                    }
                ),
                "missing-block-import-outcome-capability" => JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        payload = "{}",
                        protocolVersion = WorkerProtocol.Version,
                        capabilities = WorkerProtocol
                            .RequiredCapabilities.Where(capability =>
                                capability != "typed-block-import-outcome-v1"
                            )
                            .ToArray(),
                    }
                ),
                "missing-type-import-outcome-capability" => JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        payload = "{}",
                        protocolVersion = WorkerProtocol.Version,
                        capabilities = WorkerProtocol
                            .RequiredCapabilities.Where(capability =>
                                capability != "typed-type-import-outcome-v1"
                            )
                            .ToArray(),
                    }
                ),
                "missing-plc-tag-comments-capability" => JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        payload = "{}",
                        protocolVersion = WorkerProtocol.Version,
                        capabilities = WorkerProtocol
                            .RequiredCapabilities.Where(capability =>
                                capability != "plc-tag-comments-v1"
                            )
                            .ToArray(),
                    }
                ),
                "missing-plc-write-execution-evidence-capability" => JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        payload = "{}",
                        protocolVersion = WorkerProtocol.Version,
                        capabilities = WorkerProtocol
                            .RequiredCapabilities.Where(capability =>
                                capability != "plc-write-execution-evidence-v1"
                            )
                            .ToArray(),
                    }
                ),
                "missing-network-write-execution-evidence-capability" => JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        payload = "{}",
                        protocolVersion = WorkerProtocol.Version,
                        capabilities = WorkerProtocol
                            .RequiredCapabilities.Where(capability =>
                                capability != "network-write-execution-evidence-v1"
                            )
                            .ToArray(),
                    }
                ),
                "missing-hmi-write-execution-evidence-capability" => JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        payload = "{}",
                        protocolVersion = WorkerProtocol.Version,
                        capabilities = WorkerProtocol
                            .RequiredCapabilities.Where(capability =>
                                capability != "hmi-write-execution-evidence-v1"
                            )
                            .ToArray(),
                    }
                ),
                "missing-portal-selection-capabilities" => JsonSerializer.Serialize(
                    new
                    {
                        success = true,
                        payload = "{}",
                        protocolVersion = WorkerProtocol.Version,
                        capabilities = WorkerProtocol
                            .RequiredCapabilities.Where(capability =>
                                capability != "portal-process-listing-v1"
                                && capability != "portal-project-selection-v1"
                            )
                            .ToArray(),
                    }
                ),
                _ => throw new InvalidOperationException($"Unknown legacy mode '{legacyMode}'."),
            };
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "hello-response"),
                helloResponse,
                new UTF8Encoding(false)
            );
            using var transport = ScriptedWorker.CreateTransport(
                "legacy-hello",
                tempDirectory,
                TimeSpan.FromSeconds(5)
            );
            WorkerRequest unsentRequest = legacyMode switch
            {
                "missing-network-write-execution-evidence-capability" => new()
                {
                    Method = "configure_network_device",
                    ProjectPath = "C:\\Projects\\MustNeverBeSent.ap21",
                    DeviceName = "MustNeverBeSent",
                    NodeId = "MustNeverBeSent",
                    IpAddress = "192.168.1.2",
                },
                "missing-hmi-write-execution-evidence-capability" => new()
                {
                    Method = "hmi_create_tag_table",
                    ProjectPath = "C:\\Projects\\MustNeverBeSent.ap21",
                    HmiWrite = new() { TableName = "MustNeverBeSent" },
                },
                "missing-type-import-outcome-capability" => new()
                {
                    Method = "update_type_content",
                    ProjectPath = "C:\\Projects\\MustNeverBeSent.ap21",
                    TypePath = "PLC_1/Types/MustNeverBeSent",
                    Content = "MustNeverBeSentContent",
                    Format = SourceFormatNames.Source,
                },
                _ => new()
                {
                    Method = "update_block_logic",
                    ProjectPath = "C:\\Projects\\MustNeverBeSent.ap21",
                    BlockPath = "PLC_1/Blocks/MustNeverBeSent",
                    Content = "MustNeverBeSentContent",
                    Format = SourceFormatNames.Source,
                },
            };

            var exception =
                await Assert.ThrowsAsync<PersistentWorkerTransport.WorkerProtocolMismatchException>(
                    () =>
                        transport.SendAsync(unsentRequest)
                );

            Assert.Contains(
                "protocol handshake failed before any Siemens operation",
                exception.Message
            );
            var sentLines = await ReadRequestLogAsync(requestLogPath);
            Assert.Single(sentLines);

            using var helloDocument = JsonDocument.Parse(sentLines[0]);
            Assert.Equal("hello", helloDocument.RootElement.GetProperty("method").GetString());
            Assert.Equal(
                WorkerProtocol.Version,
                helloDocument.RootElement.GetProperty("protocolVersion").GetString()
            );
            Assert.DoesNotContain(unsentRequest.Method, sentLines[0]);
            Assert.DoesNotContain("MustNeverBeSent", sentLines[0]);
            Assert.DoesNotContain("MustNeverBeSentContent", sentLines[0]);
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    private static async Task<string[]> ReadRequestLogAsync(string path)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (!File.Exists(path) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        return File.Exists(path) ? await File.ReadAllLinesAsync(path) : Array.Empty<string>();
    }
}
