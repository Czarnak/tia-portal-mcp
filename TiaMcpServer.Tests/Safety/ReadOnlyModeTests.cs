using System.Reflection;
using ModelContextProtocol.Server;
using TiaMcpServer.Cli;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Diagnostics;
using TiaMcpServer.Network;
using TiaMcpServer.OpennessWorker.Worker;
using TiaMcpServer.Safety;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tests.Worker;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Safety;

/// <summary>
/// Comprehensive tests for the read-only safety mode: configuration, policy catalog,
/// host-side enforcement, worker-side authorization, tool discovery, and batch behavior.
/// </summary>
[Collection(RealWorkerProcessCollection.Name)]
public class ReadOnlyModeTests
{
    [Fact]
    public void HmiPolicyKeys_AreExactlyTheCatalogWorkerMethods()
    {
        var expected = TiaMcpServer
            .Hmi.HmiOperationCatalog.OperationNames.Concat(
                TiaMcpServer.Hmi.HmiWriteCatalog.OperationNames
            )
            .Select(TiaMcpServer.Hmi.HmiOperationCatalog.WorkerMethod)
            .ToHashSet(StringComparer.Ordinal);
        var actual = OperationPolicyCatalog
            .AllOperationNames.Where(n => n.StartsWith("hmi_", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(29, expected.Count);
        Assert.True(expected.SetEquals(actual));
        foreach (var op in TiaMcpServer.Hmi.HmiWriteCatalog.OperationNames)
            Assert.Equal(
                OperationCapability.ProjectMutation,
                OperationPolicyCatalog.GetCapability(
                    TiaMcpServer.Hmi.HmiOperationCatalog.WorkerMethod(op)
                )
            );
    }

    #region Configuration Tests

    [Fact]
    public void DefaultMode_IsReadOnly()
    {
        var result = AccessModeParser.Parse(Array.Empty<string>(), _ => null);
        Assert.True(result.IsValid);
        Assert.Equal(McpAccessMode.ReadOnly, result.Mode);
    }

    [Fact]
    public void ReadOnlyFlag_ResolvesToReadOnly()
    {
        var result = AccessModeParser.Parse(new[] { "--read-only" });
        Assert.True(result.IsValid);
        Assert.Equal(McpAccessMode.ReadOnly, result.Mode);
    }

    [Fact]
    public void ReadWriteFlag_ResolvesToReadWrite()
    {
        var result = AccessModeParser.Parse(new[] { "--read-write" });
        Assert.True(result.IsValid);
        Assert.Equal(McpAccessMode.ReadWrite, result.Mode);
    }

    [Fact]
    public void AccessMode_Argument_ResolvesCorrectly()
    {
        var result = AccessModeParser.Parse(new[] { "--access-mode", "read-only" });
        Assert.True(result.IsValid);
        Assert.Equal(McpAccessMode.ReadOnly, result.Mode);
    }

    [Fact]
    public void AccessMode_Equals_Syntax_ResolvesCorrectly()
    {
        var result = AccessModeParser.Parse(new[] { "--access-mode=read-only" });
        Assert.True(result.IsValid);
        Assert.Equal(McpAccessMode.ReadOnly, result.Mode);
    }

    [Fact]
    public void AccessMode_ReadWrite_Argument_ResolvesCorrectly()
    {
        var result = AccessModeParser.Parse(new[] { "--access-mode", "read-write" });
        Assert.True(result.IsValid);
        Assert.Equal(McpAccessMode.ReadWrite, result.Mode);
    }

    [Fact]
    public void EnvironmentVariable_ResolvesCorrectly()
    {
        try
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", "read-only");
            var result = AccessModeParser.Parse(Array.Empty<string>());
            Assert.True(result.IsValid);
            Assert.Equal(McpAccessMode.ReadOnly, result.Mode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", null);
        }
    }

    [Fact]
    public void CLI_Overrides_EnvironmentVariable()
    {
        try
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", "read-only");
            var result = AccessModeParser.Parse(new[] { "--access-mode", "read-write" });
            Assert.True(result.IsValid);
            Assert.Equal(McpAccessMode.ReadWrite, result.Mode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", null);
        }
    }

    [Fact]
    public void InvalidValue_FailsClearly()
    {
        var result = AccessModeParser.Parse(new[] { "--access-mode", "invalid" });
        Assert.False(result.IsValid);
        Assert.Contains("Invalid access mode", result.Error);
    }

    [Fact]
    public void EmptyValue_FailsClearly()
    {
        var result = AccessModeParser.ParseValue("");
        Assert.False(result.IsValid);
        Assert.Contains("empty", result.Error);
    }

    [Fact]
    public void ParseValue_IsCaseInsensitive()
    {
        var result = AccessModeParser.ParseValue("READ-ONLY");
        Assert.True(result.IsValid);
        Assert.Equal(McpAccessMode.ReadOnly, result.Mode);
    }

    #endregion

    #region Policy Catalog Tests

    [Fact]
    public void EveryKnownOperation_HasExactlyOneClassification()
    {
        var operations = OperationPolicyCatalog.AllOperationNames;
        Assert.NotEmpty(operations);

        foreach (var op in operations)
        {
            var cap = OperationPolicyCatalog.GetCapability(op);
            Assert.NotNull(cap);
        }
    }

    [Fact]
    public void UnclassifiedOperation_IsDeniedInReadOnlyMode()
    {
        Assert.False(
            OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, "nonexistent_operation")
        );
        Assert.False(OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, ""));
        Assert.False(
            OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, "future_mutation_op")
        );
    }

    [Fact]
    public void FullMode_AllowsAllClassifiedOperations()
    {
        foreach (var op in OperationPolicyCatalog.AllOperationNames)
        {
            Assert.True(OperationPolicyCatalog.IsAllowed(McpAccessMode.Full, op));
        }
    }

    public static IEnumerable<object[]> IdentityOptionalOperations =>
        new[]
        {
            "get_project_status",
            "get_basic_project_status",
            "list_tia_portal_processes",
            "list_server_connections",
            "list_server_groups",
            "list_server_projects",
            "list_local_sessions",
            "get_lock_state",
            "select_portal_project",
            "open_project",
            "create_project",
        }.Select(operation => new object[] { operation });

    [Theory]
    [MemberData(nameof(IdentityOptionalOperations))]
    public void ExpectedSessionIdentityPolicy_PreservesNeutralAndLifecycleEntryPoints(
        string operation
    )
    {
        Assert.False(OperationPolicyCatalog.RequiresExpectedSessionIdentity(operation));
    }

    [Fact]
    public void ExpectedSessionIdentityPolicy_RequiresEveryRegisteredContentMethod()
    {
        var optional = IdentityOptionalOperations
            .Select(row => (string)row[0])
            .ToHashSet(StringComparer.Ordinal);
        foreach (
            var operation in OperationPolicyCatalog.AllOperationNames.Where(op =>
                !optional.Contains(op)
            )
        )
            Assert.True(
                OperationPolicyCatalog.RequiresExpectedSessionIdentity(operation),
                operation
            );
    }

    [Theory]
    [InlineData("read_hardware_config", true)]
    [InlineData("list_tia_portal_processes", false)]
    [InlineData("select_portal_project", false)]
    [InlineData("get_block_content", true)]
    [InlineData("get_type_content", true)]
    [InlineData("open_project", false)]
    [InlineData("create_project", false)]
    [InlineData("compile_check", true)]
    [InlineData("probe_project_status_for_lifecycle", true)]
    [InlineData("probe_open_project_rebind", true)]
    [InlineData("update_block_logic", true)]
    [InlineData("unknown-operation", true)]
    [InlineData("get_type_content_unrecognized", true)]
    [InlineData("update_type_content", true)]
    [InlineData("create_type", true)]
    [InlineData("delete_type", true)]
    [InlineData("", true)]
    public void ExpectedSessionIdentityPolicy_IsFailClosed(string operation, bool expected)
    {
        Assert.Equal(expected, OperationPolicyCatalog.RequiresExpectedSessionIdentity(operation));
    }

    [Theory]
    [InlineData("get_project_status")]
    [InlineData("list_tia_portal_processes")]
    [InlineData("select_portal_project")]
    [InlineData("browse_project_tree_v3_snapshot")]
    [InlineData("read_hardware_config")]
    [InlineData("search_equipment_catalog")]
    [InlineData("read_cross_references")]
    [InlineData("list_tag_tables")]
    [InlineData("get_block_content")]
    [InlineData("get_type_content")]
    [InlineData("list_network_objects")]
    [InlineData("inspect_network_object")]
    [InlineData("vci_list_workspaces")]
    [InlineData("vci_list_mappings")]
    [InlineData("vci_supported_formats")]
    [InlineData("vci_plan")]
    public void ReadOnlyMode_AllowsApprovedOperations(string operation)
    {
        Assert.True(OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, operation));
    }

    [Theory]
    [InlineData("compile_check")]
    [InlineData("probe_open_project_rebind")]
    [InlineData("open_project")]
    [InlineData("create_project")]
    [InlineData("save_project")]
    [InlineData("save_project_as")]
    [InlineData("archive_project")]
    [InlineData("close_project")]
    [InlineData("update_block_logic")]
    [InlineData("patch_block_logic")]
    [InlineData("update_type_content")]
    [InlineData("create_type")]
    [InlineData("delete_type")]
    [InlineData("get_type_content_unrecognized")]
    [InlineData("create_block")]
    [InlineData("delete_block")]
    [InlineData("create_block_group")]
    [InlineData("delete_block_group")]
    [InlineData("create_type_group")]
    [InlineData("delete_type_group")]
    [InlineData("create_tag_table")]
    [InlineData("delete_tag_table")]
    [InlineData("create_tag")]
    [InlineData("update_tag")]
    [InlineData("delete_tag")]
    [InlineData("create_user_constant")]
    [InlineData("update_user_constant")]
    [InlineData("delete_user_constant")]
    [InlineData("add_network_device")]
    [InlineData("configure_network_device")]
    [InlineData("create_subnet")]
    [InlineData("update_subnet")]
    [InlineData("delete_subnet")]
    [InlineData("hmi_create_tag_table")]
    [InlineData("hmi_update_tag_table")]
    [InlineData("hmi_delete_tag_table")]
    [InlineData("hmi_create_tag")]
    [InlineData("hmi_update_tag")]
    [InlineData("hmi_delete_tag")]
    [InlineData("hmi_create_alarm")]
    [InlineData("hmi_update_alarm")]
    [InlineData("hmi_delete_alarm")]
    [InlineData("vci_create_workspace")]
    [InlineData("vci_delete_workspace")]
    [InlineData("vci_export")]
    [InlineData("vci_sync_to_workspace")]
    [InlineData("vci_sync_to_project")]
    [InlineData("vci_delete_mapping")]
    public void ReadOnlyMode_DeniesProhibitedOperations(string operation)
    {
        Assert.False(OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, operation));
    }

    [Theory]
    [InlineData(McpAccessMode.ReadWrite)]
    [InlineData(McpAccessMode.Full)]
    public void WritableModes_AllowPublicPatchOperation(McpAccessMode mode)
    {
        Assert.Equal(
            OperationCapability.ProjectMutation,
            OperationPolicyCatalog.GetCapability("patch_block_logic")
        );
        Assert.True(OperationPolicyCatalog.IsAllowed(mode, "patch_block_logic"));
    }

    [Fact]
    public void CompileCheck_IsExplicitlyDeniedInReadOnlyMode()
    {
        Assert.Equal(
            OperationCapability.Compile,
            OperationPolicyCatalog.GetCapability("compile_check")
        );
        Assert.False(OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, "compile_check"));
    }

    [Fact]
    public void RebindProbe_IsProjectLifecycleAndRequiresExpectedIdentity()
    {
        Assert.Equal(
            OperationCapability.ProjectLifecycle,
            OperationPolicyCatalog.GetCapability("probe_open_project_rebind")
        );
        Assert.True(
            OperationPolicyCatalog.RequiresExpectedSessionIdentity("probe_open_project_rebind")
        );
        Assert.False(
            OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, "probe_open_project_rebind")
        );
    }

    #endregion

    #region Host Enforcement Tests

    [Fact]
    public void OperationAccessPolicy_ReadOnly_DeniesWriteOperations()
    {
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        var result = policy.Authorize("update_block_logic");
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
        Assert.Contains("update_block_logic", result.Error);
        Assert.Contains("read-only", result.Error);
    }

    [Fact]
    public void OperationAccessPolicy_ReadOnly_DeniesCompileCheck()
    {
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        var result = policy.Authorize("compile_check");
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
    }

    [Fact]
    public void OperationAccessPolicy_ReadOnly_AllowsReadOperations()
    {
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        Assert.Null(policy.Authorize("get_project_status"));
        Assert.Null(policy.Authorize("browse_project_tree_v3_snapshot"));
        Assert.Null(policy.Authorize("get_block_content"));
        Assert.Null(policy.Authorize("get_type_content"));
    }

    [Fact]
    public void OperationAccessPolicy_ReadWrite_AllowsEditsCompileAndLifecycle()
    {
        var policy = new OperationAccessPolicy(McpAccessMode.ReadWrite);
        Assert.Null(policy.Authorize("update_block_logic"));
        Assert.Null(policy.Authorize("compile_check"));
        Assert.Null(policy.Authorize("get_project_status"));
        Assert.Null(policy.Authorize("open_project"));
        Assert.Null(policy.Authorize("create_project"));
        Assert.Null(policy.Authorize("save_project"));
        Assert.Null(policy.Authorize("save_project_as"));
        Assert.Null(policy.Authorize("archive_project"));
        Assert.Null(policy.Authorize("close_project"));
    }

    [Fact]
    public void OperationAccessPolicy_DeniesLifecycleOperations()
    {
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        Assert.NotNull(policy.Authorize("open_project"));
        Assert.NotNull(policy.Authorize("create_project"));
        Assert.NotNull(policy.Authorize("save_project"));
        Assert.NotNull(policy.Authorize("save_project_as"));
        Assert.NotNull(policy.Authorize("archive_project"));
        Assert.NotNull(policy.Authorize("close_project"));
    }

    [Fact]
    public void OperationAccessPolicy_DeniesUnknownOperations()
    {
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        var result = policy.Authorize("unknown_future_op");
        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
    }

    #endregion

    #region Host Client Enforcement Tests

    [Fact]
    public async Task OpennessWorkerClient_ReadOnly_DeniesBeforeWorkerInvocation()
    {
        var binding = new ProjectSessionBinding(null);
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        var client = new OpennessWorkerClient(
            binding,
            workerExecutablePath: "/nonexistent/path",
            accessPolicy: policy
        );

        var result = await client.UpdateBlockLogicAsync("Main", "yaml");

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
        Assert.Contains("update_block_logic", result.Error);
        Assert.Contains("read-only", result.Error);
    }

    [Fact]
    public async Task OpennessWorkerClient_ReadOnly_DeniesOpenProject()
    {
        var binding = new ProjectSessionBinding(null);
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        var client = new OpennessWorkerClient(
            binding,
            workerExecutablePath: "/nonexistent/path",
            accessPolicy: policy
        );

        var result = await client.OpenProjectAsync("/fake/path.ap21", forceRebind: false);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
    }

    [Fact]
    public async Task OpennessWorkerClient_ReadOnly_DeniesRebindProbeWithVerifiedRuntimeBinding()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.ReadOnly, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "echo");
        var bindingBefore = binding.CaptureSnapshot();
        var sourceProjectPath = Assert.IsType<string>(bindingBefore.ProjectPath);

        var result = await client.ProbeOpenProjectRebindAsync(
            sourceProjectPath,
            @"C:\Lifecycle\B.ap21"
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
        Assert.True(bindingBefore.SameBinding(binding.CaptureSnapshot()));
    }

    [Fact]
    public async Task OpennessWorkerClient_ReadOnly_DeniesCompileCheck()
    {
        var binding = new ProjectSessionBinding(null);
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        var client = new OpennessWorkerClient(
            binding,
            workerExecutablePath: "/nonexistent/path",
            accessPolicy: policy
        );

        var result = await client.CompileCheckAsync(blockPath: null, plcName: null);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
    }

    [Fact]
    public void OpennessWorkerClient_AccessPolicy_IsExposed()
    {
        var binding = new ProjectSessionBinding(null);
        var policy = new OperationAccessPolicy(McpAccessMode.ReadOnly);
        var client = new OpennessWorkerClient(binding, accessPolicy: policy);

        Assert.NotNull(client.AccessPolicy);
        Assert.Equal(McpAccessMode.ReadOnly, client.AccessPolicy.Mode);
    }

    [Fact]
    public void OpennessWorkerClient_NoPolicy_DefaultsToReadOnly()
    {
        var binding = new ProjectSessionBinding(null);
        var client = new OpennessWorkerClient(binding);

        Assert.Equal(McpAccessMode.ReadOnly, client.AccessPolicy.Mode);
    }

    #endregion

    #region Worker Authorization Tests

    [Fact]
    public void WorkerOperationAuthorization_ParsesReadOnly()
    {
        var mode = WorkerOperationAuthorization.ParseAccessMode(
            new[] { "--access-mode", "read-only" }
        );
        Assert.Equal(McpAccessMode.ReadOnly, mode);
    }

    [Fact]
    public void WorkerOperationAuthorization_ParsesReadWrite()
    {
        var mode = WorkerOperationAuthorization.ParseAccessMode(
            new[] { "--access-mode", "read-write" }
        );
        Assert.Equal(McpAccessMode.ReadWrite, mode);
    }

    [Fact]
    public void WorkerOperationAuthorization_DefaultsToReadOnly()
    {
        var mode = WorkerOperationAuthorization.ParseAccessMode(Array.Empty<string>());
        Assert.Equal(McpAccessMode.ReadOnly, mode);
        Assert.NotNull(WorkerOperationAuthorization.Authorize(mode, "update_block_logic"));
        Assert.False(WorkerOperationAuthorization.AllowsTiaConfirmations(mode));
    }

    [Fact]
    public void WorkerOperationAuthorization_ReadOnly_DeniesMutation()
    {
        var denial = WorkerOperationAuthorization.Authorize(
            McpAccessMode.ReadOnly,
            "update_block_logic"
        );
        Assert.NotNull(denial);
        Assert.False(denial.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, denial.FailureCategory);
        Assert.Contains("update_block_logic", denial.Error);
    }

    [Fact]
    public void WorkerOperationAuthorization_ReadOnly_DeniesLifecycle()
    {
        var denial = WorkerOperationAuthorization.Authorize(McpAccessMode.ReadOnly, "open_project");
        Assert.NotNull(denial);
        Assert.False(denial.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, denial.FailureCategory);
    }

    [Fact]
    public void WorkerOperationAuthorization_ReadOnly_AllowsReads()
    {
        Assert.Null(
            WorkerOperationAuthorization.Authorize(McpAccessMode.ReadOnly, "get_project_status")
        );
        Assert.Null(
            WorkerOperationAuthorization.Authorize(
                McpAccessMode.ReadOnly,
                "browse_project_tree_v3_snapshot"
            )
        );
        Assert.Null(
            WorkerOperationAuthorization.Authorize(McpAccessMode.ReadOnly, "get_block_content")
        );
        Assert.Null(
            WorkerOperationAuthorization.Authorize(McpAccessMode.ReadOnly, "get_type_content")
        );
    }

    [Fact]
    public void WorkerOperationAuthorization_ReadOnly_AllowsTemporaryExport()
    {
        Assert.Null(
            WorkerOperationAuthorization.Authorize(McpAccessMode.ReadOnly, "get_block_content")
        );
        Assert.Null(
            WorkerOperationAuthorization.Authorize(McpAccessMode.ReadOnly, "get_type_content")
        );
    }

    [Fact]
    public void WorkerOperationAuthorization_ReadOnly_DeniesCompile()
    {
        var denial = WorkerOperationAuthorization.Authorize(
            McpAccessMode.ReadOnly,
            "compile_check"
        );
        Assert.NotNull(denial);
        Assert.Equal(WorkerFailureCategories.AccessDenied, denial.FailureCategory);
    }

    [Fact]
    public void WorkerOperationAuthorization_Full_AllowsAllClassifiedCapabilities()
    {
        Assert.Null(
            WorkerOperationAuthorization.Authorize(McpAccessMode.Full, "update_block_logic")
        );
        Assert.Null(WorkerOperationAuthorization.Authorize(McpAccessMode.Full, "open_project"));
        Assert.Null(WorkerOperationAuthorization.Authorize(McpAccessMode.Full, "compile_check"));
    }

    #endregion

    #region Tool Discovery Tests

    [Fact]
    public void ReadOnlyMode_HasExactlyNineTools()
    {
        var networkReadType = typeof(NetworkOperationRequest).Assembly.GetType(
            "TiaMcpServer.Network.NetworkReadTools"
        );
        Assert.NotNull(networkReadType);
        var toolNames = new[]
        {
            typeof(ProjectBindingTools),
            typeof(ProjectReadTools),
            networkReadType!,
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
    }

    [Fact]
    public void FullSurface_HasExactlyTwentyOneDistinctTools()
    {
        var toolNames = typeof(ProjectWriteTools)
            .Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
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
                "archive_project",
                "bind_project",
                "browse_project_tree",
                "close_project",
                "compile_check",
                "create_project",
                "get_project_status",
                "hmi_read",
                "hmi_write",
                "library_read",
                "library_write",
                "network_read",
                "network_write",
                "open_project",
                "plc_read",
                "plc_write",
                "read_cross_references",
                "save_project",
                "save_project_as",
                "vci_read",
                "vci_write",
            },
            toolNames
        );
    }

    [Fact]
    public void ProjectReadTools_HasGetProjectStatus()
    {
        var method = typeof(ProjectReadTools).GetMethod(
            "GetProjectStatus",
            BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance
        );
        Assert.NotNull(method);
        var attr = method!.GetCustomAttribute<McpServerToolAttribute>();
        Assert.NotNull(attr);
        Assert.Equal("get_project_status", attr.Name);
        Assert.True(attr.ReadOnly);
        Assert.False(attr.Destructive);
    }

    [Fact]
    public void NetworkReadTools_HasNetworkRead()
    {
        var type = typeof(NetworkOperationRequest).Assembly.GetType(
            "TiaMcpServer.Network.NetworkReadTools"
        );
        Assert.NotNull(type);
        var method = type!.GetMethod("NetworkRead", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        var attr = method!.GetCustomAttribute<McpServerToolAttribute>();
        Assert.NotNull(attr);
        Assert.Equal("network_read", attr!.Name);
        Assert.True(attr.ReadOnly);
        Assert.False(attr.Destructive);
    }

    [Fact]
    public void ProjectWriteTools_HasAllSixWriteTools()
    {
        var writeToolNames = typeof(ProjectWriteTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(name => name is not null)
            .OrderBy(name => name)
            .ToArray();

        Assert.Equal(
            new[]
            {
                "archive_project",
                "close_project",
                "create_project",
                "open_project",
                "save_project",
                "save_project_as",
            },
            writeToolNames
        );
    }

    #endregion

    #region Failure Category Tests

    [Fact]
    public void AccessDenied_IsKnownFailureCategory()
    {
        Assert.True(WorkerFailureCategories.IsKnown(WorkerFailureCategories.AccessDenied));
    }

    [Fact]
    public void AccessDenied_CanBeUsedInWorkerCallResult()
    {
        var result = WorkerCallResult.Fail(
            WorkerFailureCategories.AccessDenied,
            "Operation 'update_block_logic' is disabled in read-only mode."
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
        Assert.Contains("update_block_logic", result.Error);
    }

    #endregion

    #region ProjectWriteTools Coverage Tests

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProjectWriteTools_ReadOnlyRejectsSingleCallsAndDryRunsBeforeTransport(
        bool dryRun
    )
    {
        using var audit = new TempAuditDirectory();
        var binding = new ProjectSessionBinding(@"C:\Fixture\Line.ap21");
        var before = binding.CaptureSnapshot();
        using var client = new OpennessWorkerClient(
            binding,
            workerExecutablePath: "worker-must-not-start.exe",
            accessPolicy: new OperationAccessPolicy(McpAccessMode.ReadOnly)
        );
        var execution = LifecycleTestCalls.Execution(client, audit);
        var calls = new Func<Task<ModelContextProtocol.Protocol.CallToolResult>>[]
        {
            () =>
                ProjectWriteTools.OpenProject(
                    client,
                    execution,
                    @"C:\Fixture\Other.ap21",
                    forceRebind: true,
                    dryRun: dryRun
                ),
            () =>
                ProjectWriteTools.CreateProject(
                    client,
                    execution,
                    audit.Path,
                    "Fixture",
                    dryRun: dryRun
                ),
            () => ProjectWriteTools.SaveProject(client, execution, dryRun: dryRun),
            () =>
                ProjectWriteTools.SaveProjectAs(
                    client,
                    execution,
                    audit.Path,
                    "Copy",
                    dryRun: dryRun
                ),
            () =>
                ProjectWriteTools.ArchiveProject(
                    client,
                    execution,
                    audit.Path,
                    "Archive",
                    dryRun: dryRun
                ),
            () => ProjectWriteTools.CloseProject(client, execution, dryRun: dryRun),
        };
        foreach (var call in calls)
        {
            LifecycleTestCalls.Rejected(await call(), WorkerFailureCategories.AccessDenied);
            Assert.True(before.SameBinding(binding.CaptureSnapshot()));
            Assert.Null(
                typeof(OpennessWorkerClient)
                    .GetField("_transport", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(client)
            );
        }
        Assert.Equal(6, LifecycleTestCalls.AuditCount(audit));
    }

    #endregion

    #region Doctor Access Mode Coverage Tests

    [Fact]
    public void DoctorJsonRenderer_WithReadOnlyAccessMode_IncludesAccessMode()
    {
        var report = new DoctorReport(
            DiagnosticStatus.Passed,
            DateTimeOffset.UtcNow,
            "1.0.0",
            new DoctorSummary(1, 0, 0),
            new[] { new DiagnosticCheckResult("test", "Test", DiagnosticStatus.Passed, "ok") }
        );

        var json = DoctorJsonRenderer.Render(
            report,
            verbose: false,
            accessMode: McpAccessMode.ReadOnly
        );

        Assert.Contains("\"accessMode\": \"read-only\"", json);
    }

    [Fact]
    public void DoctorJsonRenderer_WithReadWriteAccessMode_IncludesAccessMode()
    {
        var report = new DoctorReport(
            DiagnosticStatus.Passed,
            DateTimeOffset.UtcNow,
            "1.0.0",
            new DoctorSummary(1, 0, 0),
            new[] { new DiagnosticCheckResult("test", "Test", DiagnosticStatus.Passed, "ok") }
        );

        var json = DoctorJsonRenderer.Render(
            report,
            verbose: false,
            accessMode: McpAccessMode.ReadWrite
        );

        Assert.Contains("\"accessMode\": \"read-write\"", json);
    }

    [Fact]
    public void DoctorJsonRenderer_WithoutAccessMode_OmitsAccessMode()
    {
        var report = new DoctorReport(
            DiagnosticStatus.Passed,
            DateTimeOffset.UtcNow,
            "1.0.0",
            new DoctorSummary(1, 0, 0),
            new[] { new DiagnosticCheckResult("test", "Test", DiagnosticStatus.Passed, "ok") }
        );

        var json = DoctorJsonRenderer.Render(report, verbose: false, accessMode: null);

        Assert.DoesNotContain("accessMode", json);
    }

    [Fact]
    public void DoctorTextRenderer_WithReadOnlyAccessMode_ShowsReadOnly()
    {
        var report = new DoctorReport(
            DiagnosticStatus.Passed,
            DateTimeOffset.UtcNow,
            "1.0.0",
            new DoctorSummary(1, 0, 0),
            new[] { new DiagnosticCheckResult("test", "Test", DiagnosticStatus.Passed, "ok") }
        );

        var writer = new StringWriter();
        DoctorTextRenderer.Render(
            report,
            verbose: false,
            writer,
            accessMode: McpAccessMode.ReadOnly
        );

        var output = writer.ToString();
        Assert.Contains("Access mode: READ-ONLY", output);
    }

    [Fact]
    public void DoctorTextRenderer_WithReadWriteAccessMode_ShowsReadWrite()
    {
        var report = new DoctorReport(
            DiagnosticStatus.Passed,
            DateTimeOffset.UtcNow,
            "1.0.0",
            new DoctorSummary(1, 0, 0),
            new[] { new DiagnosticCheckResult("test", "Test", DiagnosticStatus.Passed, "ok") }
        );

        var writer = new StringWriter();
        DoctorTextRenderer.Render(
            report,
            verbose: false,
            writer,
            accessMode: McpAccessMode.ReadWrite
        );

        var output = writer.ToString();
        Assert.Contains("Access mode: READ-WRITE", output);
    }

    [Fact]
    public void DoctorTextRenderer_WithoutAccessMode_OmitsAccessModeLine()
    {
        var report = new DoctorReport(
            DiagnosticStatus.Passed,
            DateTimeOffset.UtcNow,
            "1.0.0",
            new DoctorSummary(1, 0, 0),
            new[] { new DiagnosticCheckResult("test", "Test", DiagnosticStatus.Passed, "ok") }
        );

        var writer = new StringWriter();
        DoctorTextRenderer.Render(report, verbose: false, writer, accessMode: null);

        var output = writer.ToString();
        Assert.DoesNotContain("Access mode:", output);
    }

    [Fact]
    public void DoctorCliParser_EnvVarReadOnly_DetectsReadOnlyMode()
    {
        try
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", "read-only");
            var options = DoctorCliParser.Parse(Array.Empty<string>());
            Assert.True(options.Valid);
            Assert.Equal(McpAccessMode.ReadOnly, options.AccessMode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", null);
        }
    }

    [Fact]
    public void DoctorCliParser_EnvVarReadWrite_DetectsReadWriteMode()
    {
        try
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", "read-write");
            var options = DoctorCliParser.Parse(Array.Empty<string>());
            Assert.True(options.Valid);
            Assert.Equal(McpAccessMode.ReadWrite, options.AccessMode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", null);
        }
    }

    [Fact]
    public void DoctorCliParser_NoEnvVar_DefaultsToReadOnly()
    {
        try
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", null);
            var options = DoctorCliParser.Parse(Array.Empty<string>());
            Assert.True(options.Valid);
            Assert.Equal(McpAccessMode.ReadOnly, options.AccessMode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TIA_MCP_ACCESS_MODE", null);
        }
    }

    [Fact]
    public void DoctorCliParser_InvalidEnvVar_FailsLikeServer()
    {
        static string? Env(string name) => name == "TIA_MCP_ACCESS_MODE" ? "invalid" : null;

        var options = DoctorCliParser.Parse(Array.Empty<string>(), Env);
        var server = AccessModeParser.Parse(Array.Empty<string>(), Env);

        Assert.False(server.IsValid);
        Assert.False(options.Valid);
        Assert.Equal(server.Error, options.ParseError);
        Assert.Equal(
            "Invalid TIA_MCP_ACCESS_MODE value 'invalid'. Valid values: 'read-only', 'read-write', 'full'.",
            server.Error
        );
    }

    [Fact]
    public void DoctorCliParser_CliModeOverridesInvalidEnvVar()
    {
        static string? Env(string name) => name == "TIA_MCP_ACCESS_MODE" ? "invalid" : null;

        var options = DoctorCliParser.Parse(new[] { "--read-only" }, Env);

        Assert.True(options.Valid);
        Assert.Equal(McpAccessMode.ReadOnly, options.AccessMode);
    }

    #endregion

    #region OpennessWorkerClient Without Policy Tests

    [Fact]
    public async Task OpennessWorkerClient_NoPolicy_DeniesWritesBeforeTransport()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = new OpennessWorkerClient(
            binding,
            workerExecutablePath: "/nonexistent/path"
        );

        var result = await client.UpdateBlockLogicAsync("Main", "yaml");

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.AccessDenied, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
    }

    #endregion
}
