using System.Text.RegularExpressions;
using TiaMcpServer.OpennessWorker.Openness.Network;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Network;

public sealed class NetworkDeviceCreatorWorkerContractTests
{
    [Fact]
    public void Preflight_AllDependencySelectorsPrecedeFirstScalarSetter()
    {
        var source = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkDeviceConfigurator.cs");
        var firstSetter = source.IndexOf("ApplyNodeAttribute(node,", StringComparison.Ordinal);
        var preflight = source[..firstSetter];
        Assert.Contains("var prepared = ResolveConfiguration(", preflight);
        Assert.Contains("var current = RecheckConfiguration(", preflight);
        Assert.Contains("NetworkSubnetSelection.Resolve(project, subnetId!)", source);
        Assert.Contains("FindExactlyOneIoSystem(subnet, number)", source);
        Assert.Contains("resolved.OwningInterface!.IoConnectors", source);
    }

    [Fact]
    public void Preflight_NativeDependencyErrorsEscapeAndMissingConnectorFailsBeforeMutation()
    {
        var source = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkDeviceConfigurator.cs");
        var preflight = source[source.IndexOf("private static ConfigurationSelection ResolveConfiguration(", StringComparison.Ordinal)
            ..source.IndexOf("private static ConfigurationSelection RecheckConfiguration(", StringComparison.Ordinal)];
        Assert.DoesNotContain("catch (EngineeringException", preflight);
        Assert.DoesNotContain("Requested network dependency discovery was unreadable.", preflight);
        Assert.Contains("if (ioConnector is null)", preflight);
        Assert.Contains("WorkerFailureCategories.TargetNotFound", preflight);
        Assert.Contains("the selected network interface exposes no IO connector, so ioSystem cannot be attached. No configuration was attempted.", preflight);
        Assert.True(preflight.IndexOf("FindExactlyOneIoSystem(", StringComparison.Ordinal)
            < preflight.IndexOf("resolved.OwningInterface!.IoConnectors", StringComparison.Ordinal));
    }

    [Fact]
    public void Rejection_StopsAtFirstSiemensExceptionAndCarriesAppliedSubset()
    {
        var source = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkDeviceConfigurator.cs");
        Assert.Contains("WorkerExecution.Classify(", source);
        Assert.Contains("configureNetworkDeviceOutcome: result", source);
        Assert.DoesNotContain("IoSystemSkipReason", source);
    }

    [Fact]
    public void PnDeviceNameAutoGeneration_IsSetBeforePnDeviceName()
    {
        var source = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkDeviceConfigurator.cs");
        var autoGeneration = source.IndexOf("NetworkSettingKeys.PnDeviceNameAutoGeneration, generated", StringComparison.Ordinal);
        var name = source.IndexOf("ApplyNodeAttribute(node, NetworkSettingKeys.PnDeviceName, pnDeviceName", StringComparison.Ordinal);
        Assert.True(autoGeneration >= 0 && name > autoGeneration);
    }

    [Fact]
    public void SelectionCertainty_DeviceAndInterfaceDiscoveryCannotDropUnreadableCandidates()
    {
        var source = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkDeviceConfigurator.cs");
        Assert.Contains("NetworkObjectSelectorResolver.ResolveNode(project, target)", source);
        Assert.Contains("if (!selection.Success) throw new WorkerOperationException(selection.FailureCategory!, selection.Error!);", source);

        // Selection certainty now belongs to the shared resolver, including bare requests.
        var resolver = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkObjectSelectorResolver.cs");
        Assert.Contains("string.IsNullOrWhiteSpace(candidate.Name)", resolver);
        Assert.Contains("The device-name namespace has unreadable required identity evidence.", resolver);
        Assert.Contains("The device-name namespace could not be read completely.", resolver);
        Assert.Contains("NetworkNodeReadSelectorBuilder.MatchNode(EnumerateNodes(deviceMatch.Value!), target.NodeId,", resolver);
        Assert.Contains("The device's full node namespace could not be read completely.", resolver);
        Assert.Contains("The selected owner's network interface could not be read.", resolver);
        Assert.Contains("The selected interface node collection could not be read.", resolver);
        Assert.DoesNotContain("Skipping network interface lookup", resolver);
        var matcher = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkNodeReadSelectorBuilder.cs");
        Assert.Contains("Node namespace has unreadable identity evidence.", matcher);
        Assert.Contains("Node namespace could not be read completely.", matcher);
        var subnet = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkSubnetSelection.cs");
        Assert.Contains("NetworkPostconditionChecks.ClassifySelection(matches.Count, complete)", subnet);
        Assert.Contains("string.IsNullOrWhiteSpace(candidateId)", subnet);
    }

    [Fact]
    public void Create_UsesTypeItemNameThenDeviceNameForCreateWithItem()
    {
        var source = RepositoryFiles.ReadSource(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkDeviceCreator.cs");
        var normalizedSource = Regex.Replace(source, @"\s+", " ");
        Assert.Contains("var devices = project.Devices;", normalizedSource);
        const string expectedCall =
            @"devices\s*\.\s*CreateWithItem\s*\(\s*typeIdentifier\s*,\s*deviceItemName\s*,\s*deviceName\s*\)";
        const string reversedCall =
            @"devices\s*\.\s*CreateWithItem\s*\(\s*typeIdentifier\s*,\s*deviceName\s*,\s*deviceItemName\s*\)";

        Assert.Single(Regex.Matches(normalizedSource, expectedCall));
        Assert.Empty(Regex.Matches(normalizedSource, reversedCall));
    }

    [Fact]
    public void Creator_SelectsCreatedItemAmongTopLevelItemsOnly()
    {
        var source = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkDeviceCreator.cs");
        Assert.Contains("NetworkPostconditionChecks.SelectCreatedItem(device.DeviceItems.Cast<DeviceItem>()", source);
    }

    [Fact]
    public void SelectCreatedItem_HeadModuleWithSameNamedChild_SelectsTopLevelItem()
    {
        // ET200SP shape: the child sub-item repeats the head module name; children are never searched.
        var head = new TopLevelItem("MCP_Test_IM");
        var selected = NetworkPostconditionChecks.SelectCreatedItem(
            new[] { new TopLevelItem("Rack_0"), head }, item => item.Name, "MCP_Test_IM");
        Assert.Same(head, selected);
    }

    [Fact]
    public void SelectCreatedItem_DuplicateTopLevelName_IsNotUnique()
    {
        var selected = NetworkPostconditionChecks.SelectCreatedItem(
            new[] { new TopLevelItem("IM"), new TopLevelItem("IM") }, item => item.Name, "IM");
        Assert.Null(selected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SelectCreatedItem_BlankSiblingName_DoesNotBlockUniqueTarget(string? siblingName)
    {
        var head = new TopLevelItem("IM");
        var selected = NetworkPostconditionChecks.SelectCreatedItem(
            new[] { new TopLevelItem(siblingName), head }, item => item.Name, "IM");
        Assert.Same(head, selected);
    }

    private sealed record TopLevelItem(string? Name);

}
