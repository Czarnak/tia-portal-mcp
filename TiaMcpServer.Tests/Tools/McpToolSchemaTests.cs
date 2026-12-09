using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Server;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Cursors;
using TiaMcpServer.Network;
using TiaMcpServer.ProjectLifecycle;
using TiaMcpServer.ProjectTree;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

/// <summary>
/// Verifies the MCP input schema the SDK actually generates for the write tools never exposes
/// the DI-injected <c>workerClient</c> parameter as model-supplied arguments.
///
/// Those tools declare <c>OpennessWorkerClient
/// workerClient</c> as plain typed parameters with no [FromServices]-style attribute, relying
/// entirely on the MCP SDK inferring "these come from DI, not the model" from
/// McpServerToolCreateOptions.Services (mirroring exactly how the real host wires tools in
/// Program.cs via WithToolsFromAssembly). If the SDK ever stopped recognizing that - a version
/// bump, a change in how Services is threaded through - every write tool's schema would gain a
/// required object argument no model can ever supply, taking down the entire write surface,
/// while attribute-only tests would stay green.
///
/// This is why it has to inspect McpServerTool.Create(...).ProtocolTool.InputSchema - the actual
/// generated JSON schema - rather than attributes.
/// </summary>
public class McpToolSchemaTests
{
    private static readonly IServiceProvider Services = BuildServices();

    private static IServiceProvider BuildServices()
    {
        var binding = new ProjectSessionBinding(null);
        var workerClient = new OpennessWorkerClient(binding);
        var protector = AuthenticatedCursorProtector.CreateProcessScoped();
        var cursorCodec = new ProjectTreeCursorCodec(protector);
        var store = new ProjectTreeSnapshotStore(TimeProvider.System);
        var projector = new ProjectTreePageProjector(cursorCodec);
        var coordinator = new ProjectTreeBrowseCoordinator(
            workerClient,
            cursorCodec,
            store,
            projector,
            TimeProvider.System
        );
        var execution = new WriteExecution(
            new OpennessWriteBindingGate(workerClient),
            new JsonlWriteAuditSink(
                Path.Combine(Path.GetTempPath(), "tia-schema-" + Guid.NewGuid().ToString("N"))
            ),
            LifecycleWriteDomain.Catalog,
            TimeProvider.System
        );
        var hardwareCodec = new HardwarePageCursorCodec(protector);
        var objectCodec = new NetworkObjectPageCursorCodec(protector);
        var hardwareProjector = new HardwarePageProjector(hardwareCodec);
        var hardwareCoordinator = new HardwarePaginationCoordinator(
            workerClient,
            hardwareCodec,
            hardwareProjector
        );
        var objectCoordinator = new NetworkObjectPaginationCoordinator(workerClient, objectCodec);
        var networkExecutor = new NetworkReadOperationExecutor(
            workerClient,
            hardwareCoordinator,
            objectCoordinator
        );
        return new FakeServiceProvider(
            binding,
            workerClient,
            coordinator,
            execution,
            protector,
            hardwareCodec,
            objectCodec,
            hardwareProjector,
            hardwareCoordinator,
            objectCoordinator,
            networkExecutor,
            new TiaMcpServer.Hmi.HmiPageCursorCodec(protector),
            new TiaMcpServer.Library.LibraryPageCursorCodec(protector)
        );
    }

    private static string[] SchemaPropertyNames(Type toolType, string methodName)
    {
        var method = toolType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);

        var tool = McpServerTool.Create(
            method!,
            target: null,
            options: new McpServerToolCreateOptions { Services = Services }
        );

        var inputSchema = tool.ProtocolTool.InputSchema;
        var names = inputSchema.TryGetProperty("properties", out var properties)
            ? properties.EnumerateObject().Select(p => p.Name).ToArray()
            : Array.Empty<string>();

        // A DoesNotContain-only assertion downstream would pass vacuously if schema generation
        // silently broke for a tool (empty/missing "properties" node) - this makes that a hard
        // failure instead of a false green.
        Assert.NotEmpty(names);
        return names;
    }

    private static Type RequiredNetworkToolType(string name)
    {
        var type = typeof(NetworkOperationRequest).Assembly.GetType($"TiaMcpServer.Network.{name}");
        Assert.NotNull(type);
        return type!;
    }

    /// <summary>Raw generated input schema JSON text, for assertions that need to see nested
    /// object shapes (e.g. <c>additionalProperties:false</c> closure) rather than just the
    /// top-level property names <see cref="SchemaPropertyNames"/> exposes.</summary>
    private static string SchemaRawText(Type toolType, string methodName)
    {
        var method = toolType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);

        var tool = McpServerTool.Create(
            method!,
            target: null,
            options: new McpServerToolCreateOptions { Services = Services }
        );

        return tool.ProtocolTool.InputSchema.GetRawText();
    }

    private static McpServerTool Tool(Type toolType, string methodName)
    {
        var method = toolType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        return McpServerTool.Create(
            method!,
            target: null,
            options: new McpServerToolCreateOptions
            {
                Services = Services,
                SchemaCreateOptions = new AIJsonSchemaCreateOptions
                {
                    TransformOptions = new AIJsonSchemaTransformOptions
                    {
                        DisallowAdditionalProperties = true,
                    },
                },
            }
        );
    }

    // Exact sets: any extra public input, including a retired confirmation argument, fails here.
    [Theory]
    [InlineData(nameof(ProjectWriteTools.OpenProject), "dryRun,forceRebind,projectPath")]
    [InlineData(
        nameof(ProjectWriteTools.CreateProject),
        "author,comment,dryRun,projectDirectory,projectName"
    )]
    [InlineData(nameof(ProjectWriteTools.SaveProject), "dryRun")]
    [InlineData(
        nameof(ProjectWriteTools.SaveProjectAs),
        "dryRun,rebind,targetDirectory,targetName"
    )]
    [InlineData(
        nameof(ProjectWriteTools.ArchiveProject),
        "archiveDirectory,archiveName,dryRun,mode,saveBeforeArchive"
    )]
    [InlineData(nameof(ProjectWriteTools.CloseProject), "dryRun,saveBeforeClose")]
    public void LifecycleSchemas_ExposeExactlyModelInputs(string methodName, string expected)
    {
        var properties = SchemaPropertyNames(typeof(ProjectWriteTools), methodName);

        Assert.Equal(
            expected.Split(','),
            properties.OrderBy(name => name, StringComparer.Ordinal).ToArray()
        );
    }

    /// <summary>
    /// Whole-assembly enumeration (not a hardcoded/spot-checked list of tool classes): finds
    /// every type carrying <see cref="McpServerToolTypeAttribute"/> in the same assembly
    /// ProjectWriteTools lives in - which, for TiaMcpServer.Tests, is the test assembly
    /// itself, since the host's tool source files are compiled directly into it (see
    /// TiaMcpServer.Tests.csproj's Compile Include entries). Counts every method on those types
    /// carrying [McpServerTool] and asserts the exact approved surface: 21 tools total, and the
    /// internal lifecycle probe (probe_project_status_for_lifecycle, never [McpServerTool]-decorated)
    /// absent.
    /// </summary>
    [Fact]
    public void McpToolSurface_ExposesExactlyTwentyOneApprovedTools()
    {
        var toolTypes = typeof(ProjectWriteTools)
            .Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null);

        var toolNames = toolTypes
            .SelectMany(t =>
                t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
            )
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>())
            .Where(a => a is not null)
            .Select(a => a!.Name)
            .OrderBy(name => name)
            .ToArray();

        var expected = new[]
        {
            "bind_project",
            "get_project_status",
            "hmi_read",
            "browse_project_tree",
            "compile_check",
            "open_project",
            "create_project",
            "save_project",
            "save_project_as",
            "archive_project",
            "close_project",
            "network_read",
            "network_write",
            "plc_read",
            "plc_write",
            "hmi_write",
            "read_cross_references",
            "vci_read",
            "vci_write",
            "library_read",
            "library_write",
        };

        Assert.Equal(expected.OrderBy(name => name), toolNames);
        Assert.DoesNotContain("probe_network_object_attributes", toolNames);
    }

    [Fact]
    public void McpReadOnlySurface_RemainsExactlyNineApprovedTools()
    {
        var toolNames = new[]
        {
            typeof(ProjectBindingTools),
            typeof(ProjectReadTools),
            RequiredNetworkToolType("NetworkReadTools"),
            typeof(TiaMcpServer.Plc.PlcReadTools),
            typeof(TiaMcpServer.Hmi.HmiReadTools),
            typeof(TiaMcpServer.CrossReferences.CrossReferenceReadTools),
            typeof(TiaMcpServer.Vci.VciReadTools),
            typeof(TiaMcpServer.Library.LibraryReadTools),
        }
            .SelectMany(type =>
                type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
            )
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .Where(attribute => attribute is not null)
            .Select(attribute => attribute!.Name)
            .OrderBy(name => name)
            .ToArray();

        Assert.Equal(
            new[]
            {
                "bind_project",
                "browse_project_tree",
                "get_project_status",
                "hmi_read",
                "library_read",
                "network_read",
                "plc_read",
                "read_cross_references",
                "vci_read",
            },
            toolNames
        );
        Assert.DoesNotContain("probe_network_object_attributes", toolNames);
    }

    [Theory]
    [InlineData(typeof(TiaMcpServer.Plc.PlcReadTools), "PlcRead")]
    [InlineData(typeof(TiaMcpServer.Network.NetworkReadTools), "NetworkRead")]
    [InlineData(typeof(TiaMcpServer.Hmi.HmiReadTools), "HmiRead")]
    [InlineData(typeof(TiaMcpServer.Vci.VciReadTools), "VciRead")]
    [InlineData(typeof(TiaMcpServer.Library.LibraryReadTools), "LibraryRead")]
    public void ReadBatchSchemas_ExposeOnlyOperations(Type toolType, string methodName)
    {
        var properties = SchemaPropertyNames(toolType, methodName);

        Assert.Equal(new[] { "operations" }, properties);
    }

    [Fact]
    public void NetworkWrite_SchemaNeverExposesInjectedServiceParameters()
    {
        var properties = SchemaPropertyNames(
            RequiredNetworkToolType("NetworkWriteTools"),
            "NetworkWrite"
        );

        Assert.Equal(new[] { "dryRun", "operations" }, properties.OrderBy(name => name).ToArray());
        Assert.DoesNotContain("workerClient", properties);
        Assert.DoesNotContain("safety", properties);
    }

    [Fact]
    public void NetworkWrite_SchemaAdvertisesSubnetLifecycleOperationNamesAndNestedFieldsClosed()
    {
        var schema = SchemaRawText(RequiredNetworkToolType("NetworkWriteTools"), "NetworkWrite");

        foreach (var operation in new[] { "create_subnet", "update_subnet", "delete_subnet" })
        {
            Assert.Contains(operation, schema, StringComparison.Ordinal);
        }

        // The exact nested request fields for the three lifecycle operations are advertised...
        foreach (
            var member in new[]
            {
                "\"subnet\"",
                "\"subnetChanges\"",
                "\"networkType\"",
                "\"highestAddress\"",
                "\"transmissionSpeed\"",
            }
        )
        {
            Assert.Contains(member, schema, StringComparison.Ordinal);
        }

        // ...and every object in the generated schema (including the new nested subnet/
        // subnetChanges shapes) is closed, so an unknown member is rejected rather than
        // silently accepted by the model-facing contract.
        Assert.Contains("\"additionalProperties\":false", schema, StringComparison.Ordinal);
    }

    [Fact]
    public void NetworkOperationCatalog_WriteOperationNamesLocksInTheSubnetLifecycleTrio()
    {
        Assert.Contains("create_subnet", NetworkOperationCatalog.WriteOperationNames);
        Assert.Contains("update_subnet", NetworkOperationCatalog.WriteOperationNames);
        Assert.Contains("delete_subnet", NetworkOperationCatalog.WriteOperationNames);

        // network_read must never advertise these as read operations.
        Assert.DoesNotContain("create_subnet", NetworkOperationCatalog.ReadOperationNames);
        Assert.DoesNotContain("update_subnet", NetworkOperationCatalog.ReadOperationNames);
        Assert.DoesNotContain("delete_subnet", NetworkOperationCatalog.ReadOperationNames);
    }

    [Fact]
    public void NetworkSelectorDescriptions_StateTheLockedRequiredAndOptionalRules()
    {
        static string DescriptionOf(string propertyName) =>
            typeof(NetworkObjectTarget)
                .GetProperty(propertyName)!
                .GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()!
                .Description;

        Assert.Contains(
            "deviceItem, networkInterface, and communicationConnection",
            DescriptionOf("ItemPath")
        );
        var interfaceNameDescription = DescriptionOf("InterfaceName");
        Assert.Contains("Optional", interfaceNameDescription);
        Assert.Contains("exact interface-name constraint", interfaceNameDescription);
        Assert.Contains(
            "networkInterface kind or node kind with an owner path",
            interfaceNameDescription
        );
        Assert.Contains("must be nonblank when supplied", interfaceNameDescription);
        Assert.Contains("Required for communicationConnection", DescriptionOf("ConnectionType"));
        Assert.Contains(
            "Required for communicationConnection",
            DescriptionOf("LocalConnectionName")
        );
        Assert.Contains("Required for S7Connection", DescriptionOf("LocalConnectionId"));
        Assert.Contains("not applicable to HmiConnection", DescriptionOf("LocalConnectionId"));
    }

    /// <summary>
    /// Minimal hand-rolled IServiceProvider (rather than pulling in Microsoft.Extensions.DependencyInjection
    /// for a ServiceCollection) - the schema generator only needs GetService(type) to resolve for
    /// the exact runtime types the tools declare, mirroring Program.cs's real DI registrations.
    /// </summary>
    private sealed class FakeServiceProvider : IServiceProvider, IServiceProviderIsService
    {
        private readonly Dictionary<Type, object> _services;

        public FakeServiceProvider(params object[] services) =>
            _services = services.ToDictionary(s => s.GetType(), s => s);

        public object? GetService(Type serviceType)
        {
            // The SDK's schema builder does not cast Services to IServiceProviderIsService - it
            // asks the container to RESOLVE one: options.Services.GetService<IServiceProviderIsService>().
            // The real Microsoft.Extensions.DependencyInjection ServiceProvider registers itself
            // as that service internally; a hand-rolled IServiceProvider has to do the same, or
            // every DI-injected parameter silently falls back to a required schema property
            // (confirmed empirically before this line was added: "workerClient" showed up as a
            // required {"type":"object"} property even though this class already implemented
            // IServiceProviderIsService.IsService below - implementing the interface was not
            // enough, resolving it through GetService is what the SDK actually calls).
            if (serviceType == typeof(IServiceProviderIsService))
            {
                return this;
            }

            return _services.TryGetValue(serviceType, out var service) ? service : null;
        }

        public bool IsService(Type serviceType) => _services.ContainsKey(serviceType);
    }

    [Fact]
    public void BrowseProjectTree_SchemaIsTheExactV3Surface()
    {
        var tool = Tool(typeof(ProjectReadTools), nameof(ProjectReadTools.BrowseProjectTree));
        var schema = tool.ProtocolTool.InputSchema;
        var properties = schema.GetProperty("properties");

        Assert.Equal(
            new[] { "cursor", "depth", "pageSize", "startSelector" },
            properties.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        Assert.False(properties.TryGetProperty("startPath", out _));
        Assert.False(properties.TryGetProperty("deviceName", out _));

        var selectorItems = properties.GetProperty("startSelector").GetProperty("items");
        Assert.Equal(JsonValueKind.Object, selectorItems.ValueKind);
        Assert.False(selectorItems.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(
            new[] { "name", "nodeType" },
            selectorItems
                .GetProperty("properties")
                .EnumerateObject()
                .Select(property => property.Name)
                .Order()
                .ToArray()
        );
        Assert.Equal(
            new[] { "name", "nodeType" },
            selectorItems
                .GetProperty("required")
                .EnumerateArray()
                .Select(item => item.GetString())
                .Order()
                .ToArray()
        );

        Assert.NotNull(tool.ProtocolTool.OutputSchema);
        var method = typeof(ProjectReadTools).GetMethod(nameof(ProjectReadTools.BrowseProjectTree));
        var attribute = method!.GetCustomAttribute<McpServerToolAttribute>();
        Assert.True(attribute!.UseStructuredContent);
        Assert.Equal(typeof(BrowseProjectTreeResponse), attribute.OutputSchemaType);
    }

    [Fact]
    public async Task OnlyBindAndOpenAcceptProjectPath()
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full
        );

        var withPath = (await harness.Client.ListToolsAsync())
            .Where(tool =>
                tool.ProtocolTool.InputSchema.GetProperty("properties")
                    .TryGetProperty("projectPath", out _)
            )
            .Select(tool => tool.Name)
            .Order()
            .ToArray();

        Assert.Equal(new[] { "bind_project", "open_project" }, withPath);
    }

    [Fact]
    public void CompileCheck_SchemaExposesOnlyModelInputs()
    {
        var properties = SchemaPropertyNames(
            typeof(ProjectEngineeringTools),
            nameof(ProjectEngineeringTools.CompileCheck)
        );

        Assert.Equal(new[] { "blockPath", "plcName" }, properties.OrderBy(name => name).ToArray());
        Assert.DoesNotContain("workerClient", properties);
        Assert.DoesNotContain("confirm", properties);
    }

    [Fact]
    public async Task EveryRegisteredToolSchemaIsClosed()
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full
        );
        var open = (await harness.Client.ListToolsAsync())
            .Where(tool =>
                !tool.ProtocolTool.InputSchema.TryGetProperty(
                    "additionalProperties",
                    out var closed
                )
                || closed.ValueKind != JsonValueKind.False
            )
            .Select(tool => tool.Name)
            .ToArray();
        Assert.True(open.Length == 0, "Open input schemas: " + string.Join(", ", open));
    }

    [Fact]
    public void LibraryMetadataSchemas_ExposeAuthorAndMetadataWritesAndKeepOperationsClosed()
    {
        var read = Tool(
            typeof(TiaMcpServer.Library.LibraryReadTools),
            "LibraryRead"
        ).ProtocolTool.InputSchema;
        var readItem = read.GetProperty("properties")
            .GetProperty("operations")
            .GetProperty("items");
        Assert.False(readItem.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(
            "boolean",
            readItem
                .GetProperty("properties")
                .GetProperty("includeMetadata")
                .GetProperty("type")[0]
                .GetString()
        );
        var write = Tool(
            typeof(TiaMcpServer.Library.LibraryWriteTools),
            "LibraryWrite"
        ).ProtocolTool.InputSchema;
        var writeItem = write
            .GetProperty("properties")
            .GetProperty("operations")
            .GetProperty("items");
        Assert.False(writeItem.GetProperty("additionalProperties").GetBoolean());
        var properties = writeItem.GetProperty("properties");
        Assert.True(properties.TryGetProperty("author", out var author));
        Assert.Contains("255 UTF-16 code units", author.GetProperty("description").GetString());
        foreach (
            var name in new[]
            {
                "comments",
                "activateLanguages",
                "editingLanguage",
                "referenceLanguage",
            }
        )
            Assert.True(properties.TryGetProperty(name, out _), name);
        Assert.False(properties.TryGetProperty("creationLanguage", out _));
        Assert.False(properties.TryGetProperty("metadataChange", out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    public async Task PlcWrite_OutputSchema_RequiresSharedCompilationMembers(
        string? protocolVersion
    )
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            clientOptions: new McpClientOptions { ProtocolVersion = protocolVersion }
        );
        var tools = await harness.Client.ListToolsAsync();
        var schema = tools
            .Single(tool => tool.Name == "plc_write")
            .ProtocolTool.OutputSchema!.Value;
        var required = schema
            .GetProperty("required")
            .EnumerateArray()
            .Select(member => member.GetString())
            .ToArray();
        Assert.Contains("compilationMode", required);
        Assert.Contains("sharedCompilations", required);
        var properties = schema.GetProperty("properties");
        Assert.Equal(
            "string",
            properties.GetProperty("compilationMode").GetProperty("type").GetString()
        );
        var compilations = properties.GetProperty("sharedCompilations");
        Assert.Equal(
            new[] { "array", "null" },
            compilations.GetProperty("type").EnumerateArray().Select(type => type.GetString())
        );
        Assert.Equal(
            new[] { "plcName", "operationIds", "stage", "report", "failure", "omission" },
            compilations
                .GetProperty("items")
                .GetProperty("required")
                .EnumerateArray()
                .Select(member => member.GetString())
        );
        Assert.Equal(
            "string",
            compilations
                .GetProperty("items")
                .GetProperty("properties")
                .GetProperty("stage")
                .GetProperty("type")
                .GetString()
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    public async Task PlcWrite_OutputSchema_DescribesOptionalReadBackEvidence(
        string? protocolVersion
    )
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            clientOptions: new McpClientOptions { ProtocolVersion = protocolVersion }
        );
        var tools = await harness.Client.ListToolsAsync();
        var schema = tools
            .Single(tool => tool.Name == "plc_write")
            .ProtocolTool.OutputSchema!.Value;
        var entry = schema
            .GetProperty("properties")
            .GetProperty("verification")
            .GetProperty("properties")
            .GetProperty("operations")
            .GetProperty("items");
        Assert.DoesNotContain(
            "readBack",
            entry.GetProperty("required").EnumerateArray().Select(member => member.GetString())
        );
        var comparison = ResolveSchemaReference(
            schema,
            entry.GetProperty("properties").GetProperty("readBack")
        );
        Assert.Equal(
            new[] { "object", "null" },
            comparison.GetProperty("type").EnumerateArray().Select(type => type.GetString())
        );
        Assert.Equal(
            new[]
            {
                "budgetExhausted",
                "comparisonScope",
                "lineEndingOnly",
                "normalizedLinesEqual",
                "observed",
                "observedChangedSpanLineCount",
                "omission",
                "rawTextEqual",
                "submitted",
                "submittedChangedSpanLineCount",
            },
            comparison
                .GetProperty("required")
                .EnumerateArray()
                .Select(member => member.GetString())
                .Order()
        );
        var properties = comparison.GetProperty("properties");
        Assert.Equal(
            "string",
            properties.GetProperty("comparisonScope").GetProperty("type").GetString()
        );
        foreach (
            var name in new[]
            {
                "rawTextEqual",
                "normalizedLinesEqual",
                "lineEndingOnly",
                "budgetExhausted",
            }
        )
            Assert.Equal("boolean", properties.GetProperty(name).GetProperty("type").GetString());
        foreach (
            var name in new[] { "submittedChangedSpanLineCount", "observedChangedSpanLineCount" }
        )
            Assert.Equal("integer", properties.GetProperty(name).GetProperty("type").GetString());
        foreach (var name in new[] { "submitted", "observed" })
        {
            var side = ResolveSchemaReference(schema, properties.GetProperty(name));
            Assert.Equal("object", side.GetProperty("type").GetString());
            Assert.Equal(
                new[] { "characterCount", "excerpt", "lineCount", "sha256" },
                side.GetProperty("required")
                    .EnumerateArray()
                    .Select(member => member.GetString())
                    .Order()
            );
            var sideProperties = side.GetProperty("properties");
            Assert.Equal(
                "string",
                sideProperties.GetProperty("sha256").GetProperty("type").GetString()
            );
            Assert.Equal(
                "integer",
                sideProperties.GetProperty("characterCount").GetProperty("type").GetString()
            );
            Assert.Equal(
                "integer",
                sideProperties.GetProperty("lineCount").GetProperty("type").GetString()
            );
            var excerpt = ResolveSchemaReference(schema, sideProperties.GetProperty("excerpt"));
            Assert.Equal(
                new[] { "budgetExhausted", "lines", "omittedCharacterCount", "omittedLineCount" },
                excerpt
                    .GetProperty("required")
                    .EnumerateArray()
                    .Select(member => member.GetString())
                    .Order()
            );
            Assert.Equal(
                "array",
                excerpt
                    .GetProperty("properties")
                    .GetProperty("lines")
                    .GetProperty("type")
                    .GetString()
            );
        }
        var omission = ResolveSchemaReference(schema, properties.GetProperty("omission"));
        Assert.Equal(
            new[] { "object", "null" },
            omission.GetProperty("type").EnumerateArray().Select(type => type.GetString())
        );
        Assert.Contains(
            "originalChars",
            omission.GetProperty("required").EnumerateArray().Select(member => member.GetString())
        );
        Assert.All(
            tools.Where(tool => tool.Name != "plc_write"),
            tool =>
                Assert.False(
                    tool.ProtocolTool.OutputSchema is { } other
                        && ContainsSchemaProperty(other, "readBack"),
                    tool.Name
                )
        );
    }

    private static JsonElement ResolveSchemaReference(JsonElement root, JsonElement schema)
    {
        while (schema.TryGetProperty("$ref", out var reference))
        {
            Assert.StartsWith("#/", reference.GetString());
            schema = root;
            foreach (var segment in reference.GetString()![2..].Split('/'))
                schema = schema.GetProperty(segment.Replace("~1", "/").Replace("~0", "~"));
        }
        return schema;
    }

    private static bool ContainsSchemaProperty(JsonElement schema, string name) =>
        schema.ValueKind switch
        {
            JsonValueKind.Object => (
                schema.TryGetProperty("properties", out var properties)
                && properties.TryGetProperty(name, out _)
            )
                || schema
                    .EnumerateObject()
                    .Any(property => ContainsSchemaProperty(property.Value, name)),
            JsonValueKind.Array => schema
                .EnumerateArray()
                .Any(value => ContainsSchemaProperty(value, name)),
            _ => false,
        };

    /// <summary>
    /// The snapshot is the tools/list outputSchema on main. Wrapped tools skip the SDK's legacy-wire
    /// reshaping, so the legacy protocol is compared too; on main both protocols emit the same schemas.
    /// Validate the optional preview ID separately so both versions of the baseline can be compared.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    public async Task OutputSchemasMatchMain(string? protocolVersion)
    {
        var snapshot = JsonNode
            .Parse(
                File.ReadAllText(
                    Path.Combine(
                        AppContext.BaseDirectory,
                        "Tools",
                        "Snapshots",
                        "output-schemas.json"
                    )
                )
            )!
            .AsObject();
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            clientOptions: new McpClientOptions { ProtocolVersion = protocolVersion }
        );
        var tools = await harness.Client.ListToolsAsync();

        Assert.Equal(
            snapshot.Select(entry => entry.Key).Order(StringComparer.Ordinal),
            tools.Select(tool => tool.Name).Order(StringComparer.Ordinal)
        );
        var previewTools = new HashSet<string>(StringComparer.Ordinal)
        {
            "archive_project",
            "close_project",
            "create_project",
            "hmi_write",
            "library_write",
            "network_write",
            "open_project",
            "plc_write",
            "save_project",
            "save_project_as",
            "vci_write",
        };
        var differing = new List<string>();
        foreach (var tool in tools)
        {
            var baseline = snapshot[tool.Name];
            var actual = tool.ProtocolTool.OutputSchema is { } schema
                ? JsonNode.Parse(schema.GetRawText())
                : null;
            if (previewTools.Contains(tool.Name))
            {
                Assert.NotNull(actual);
                RemoveCheckedPreviewId(actual.AsObject(), tool.Name, mustAdvertise: true);
                Assert.NotNull(baseline);
                RemoveCheckedPreviewId(baseline.AsObject(), tool.Name, mustAdvertise: false);
            }
            if (!JsonNode.DeepEquals(baseline, actual))
                differing.Add(tool.Name);
        }
        Assert.True(
            differing.Count == 0,
            "Output schemas differ from main: " + string.Join(", ", differing)
        );
    }

    private static void RemoveCheckedPreviewId(JsonObject schema, string tool, bool mustAdvertise)
    {
        var properties = schema["properties"]!.AsObject();
        if (!properties.TryGetPropertyValue("previewId", out var previewId))
        {
            Assert.False(mustAdvertise, $"{tool} must advertise a previewId output.");
            return;
        }

        var expected = new JsonObject { ["type"] = new JsonArray("string", "null") };
        Assert.True(
            JsonNode.DeepEquals(expected, previewId),
            $"{tool} has an unexpected previewId schema: {previewId}"
        );
        Assert.DoesNotContain(
            schema["required"]!.AsArray(),
            property => property?.GetValue<string>() == "previewId"
        );
        properties.Remove("previewId");
    }
}

[CollectionDefinition("Mcp protocol serial", DisableParallelization = true)]
public sealed class McpProtocolSerialCollection;
