using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Vci;
using Xunit;

namespace TiaMcpServer.Tests.Project;

public sealed class ProjectCapabilityCatalogTests
{
    [Theory]
    [InlineData(ProjectContainerKinds.StandaloneProject, true)]
    [InlineData(ProjectContainerKinds.LocalSession, true)]
    [InlineData(ProjectContainerKinds.ServerProject, false)]
    public void PlcTypeWritesAreProjectContent(string container, bool supported)
    {
        Assert.Equal("create_type", ProjectCapabilityCatalog.OperationFor("create_type"));
        Assert.Equal(supported, ProjectCapabilityCatalog.Supports(container, "create_type"));
        Assert.Equal("delete_type", ProjectCapabilityCatalog.OperationFor("delete_type"));
        Assert.Equal(supported, ProjectCapabilityCatalog.Supports(container, "delete_type"));
    }

    [Theory]
    [InlineData(
        ProjectContainerKinds.StandaloneProject,
        true,
        ProjectCapabilityApplicabilities.ProjectContent
    )]
    [InlineData(
        ProjectContainerKinds.LocalSession,
        true,
        ProjectCapabilityApplicabilities.ProjectContent
    )]
    [InlineData(
        ProjectContainerKinds.ServerProject,
        false,
        ProjectCapabilityApplicabilities.NotYetDelivered
    )]
    public void PatchBlockLogicIsProjectContent(
        string container,
        bool supported,
        string applicability
    )
    {
        Assert.Equal(supported, ProjectCapabilityCatalog.Supports(container, "patch_block_logic"));
        var description = Assert.Single(
            ProjectCapabilityCatalog.Describe(container),
            item => item.Operation == "patch_block_logic"
        );
        Assert.Equal(applicability, description.Applicability);
        Assert.Equal(
            "patch_block_logic",
            ProjectCapabilityCatalog.OperationFor("patch_block_logic")
        );
    }

    [Theory]
    [InlineData(
        ProjectContainerKinds.StandaloneProject,
        true,
        ProjectCapabilityApplicabilities.ProjectContent
    )]
    [InlineData(
        ProjectContainerKinds.LocalSession,
        true,
        ProjectCapabilityApplicabilities.ProjectContent
    )]
    [InlineData(
        ProjectContainerKinds.ServerProject,
        false,
        ProjectCapabilityApplicabilities.NotYetDelivered
    )]
    public void ListOpcUaServerInterfacesIsProjectContent(
        string container,
        bool supported,
        string applicability
    )
    {
        Assert.Equal(
            supported,
            ProjectCapabilityCatalog.Supports(container, "list_opcua_server_interfaces")
        );
        var description = Assert.Single(
            ProjectCapabilityCatalog.Describe(container),
            item => item.Operation == "list_opcua_server_interfaces"
        );
        Assert.Equal(applicability, description.Applicability);
    }

    [Theory]
    [InlineData("read_hardware_config", true)]
    [InlineData("read_hardware_page_candidates", true)]
    [InlineData("browse_project_tree_v3_snapshot", true)]
    [InlineData("read_cross_references", true)]
    [InlineData("get_block_content", true)]
    [InlineData("list_tag_tables", true)]
    [InlineData("list_opcua_server_interfaces", true)]
    [InlineData("hmi_list_tag_tables", true)]
    [InlineData("search_equipment_catalog", true)]
    [InlineData("compile_check", true)]
    [InlineData("save_project", true)]
    [InlineData("library_list_global_libraries", true)]
    [InlineData("library_global_list_children", true)]
    [InlineData("library_project_inspect_library", true)]
    [InlineData("library_global_plan", true)]
    [InlineData("library_project_plan", true)]
    [InlineData("library_global_open_global", true)]
    [InlineData("library_project_create_master_copy", true)]
    [InlineData("get_project_status", false)]
    [InlineData("get_basic_project_status", false)]
    [InlineData("probe_project_status_for_lifecycle", false)]
    [InlineData("open_project", false)]
    [InlineData("create_project", false)]
    [InlineData("select_portal_project", false)]
    [InlineData("list_local_sessions", false)]
    public void RequiresBoundProject_GatesContentMethodsOnly(string method, bool expected) =>
        Assert.Equal(expected, ProjectCapabilityCatalog.RequiresBoundProject(method));

    [Fact]
    public void RequiresBoundProject_GatesEveryVciRead() =>
        Assert.All(
            VciMethods.Read,
            method => Assert.True(ProjectCapabilityCatalog.RequiresBoundProject(method), method)
        );
}
