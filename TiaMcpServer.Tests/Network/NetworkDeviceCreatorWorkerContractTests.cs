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
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkDeviceConfigurator.cs"
        );
        var firstSetter = SourcePins.IndexOf(source, "ApplyNodeAttribute(node,");
        var preflight = source[..firstSetter];
        SourcePins.Contains("var prepared = ResolveConfiguration(", preflight);
        SourcePins.Contains("var current = RecheckConfiguration(", preflight);
        SourcePins.Contains("NetworkSubnetSelection.Resolve(project, subnetId!)", source);
        SourcePins.Contains("FindExactlyOneIoSystem(subnet, number)", source);
        SourcePins.Contains("resolved.OwningInterface!.IoConnectors", source);
    }

    [Fact]
    public void Preflight_NativeDependencyErrorsEscapeAndMissingConnectorFailsBeforeMutation()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkDeviceConfigurator.cs"
        );
        var preflight = source[
            SourcePins.IndexOf(
                source,
                "private static ConfigurationSelection ResolveConfiguration("
            )..SourcePins.IndexOf(
                source,
                "private static ConfigurationSelection RecheckConfiguration("
            )
        ];
        SourcePins.DoesNotContain("catch (EngineeringException", preflight);
        SourcePins.DoesNotContain(
            "Requested network dependency discovery was unreadable.",
            preflight
        );
        SourcePins.Contains("if (ioConnector is null)", preflight);
        SourcePins.Contains("WorkerFailureCategories.TargetNotFound", preflight);
        SourcePins.Contains(
            "the selected network interface exposes no IO connector, so ioSystem cannot be attached. No configuration was attempted.",
            preflight
        );
        Assert.True(
            SourcePins.IndexOf(preflight, "FindExactlyOneIoSystem(")
                < SourcePins.IndexOf(preflight, "resolved.OwningInterface!.IoConnectors")
        );
    }

    [Fact]
    public void Rejection_StopsAtFirstSiemensExceptionAndCarriesAppliedSubset()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkDeviceConfigurator.cs"
        );
        SourcePins.Contains("WorkerExecution.Classify(", source);
        SourcePins.Contains("configureNetworkDeviceOutcome: result", source);
        SourcePins.DoesNotContain("IoSystemSkipReason", source);
    }

    [Fact]
    public void SelectionCertainty_DeviceAndInterfaceDiscoveryCannotDropUnreadableCandidates()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkDeviceConfigurator.cs"
        );
        SourcePins.Contains("NetworkObjectSelectorResolver.ResolveNode(project, target)", source);
        SourcePins.Contains(
            "if (!selection.Success) throw new WorkerOperationException(selection.FailureCategory!, selection.Error!);",
            source
        );

        // Selection certainty now belongs to the shared resolver, including bare requests.
        var resolver = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkObjectSelectorResolver.cs"
        );
        SourcePins.Contains("string.IsNullOrWhiteSpace(candidate.Name)", resolver);
        SourcePins.Contains(
            "The device-name namespace has unreadable required identity evidence.",
            resolver
        );
        SourcePins.Contains("The device-name namespace could not be read completely.", resolver);
        SourcePins.Contains(
            "NetworkNodeReadSelectorBuilder.MatchNode(EnumerateNodes(deviceMatch.Value!), target.NodeId,",
            resolver
        );
        SourcePins.Contains(
            "The device's full node namespace could not be read completely.",
            resolver
        );
        SourcePins.Contains("The selected owner's network interface could not be read.", resolver);
        SourcePins.Contains("The selected interface node collection could not be read.", resolver);
        SourcePins.DoesNotContain("Skipping network interface lookup", resolver);
        var matcher = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkNodeReadSelectorBuilder.cs"
        );
        SourcePins.Contains("Node namespace has unreadable identity evidence.", matcher);
        SourcePins.Contains("Node namespace could not be read completely.", matcher);
        var subnet = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkSubnetSelection.cs"
        );
        SourcePins.Contains(
            "NetworkPostconditionChecks.ClassifySelection(matches.Count, complete)",
            subnet
        );
        SourcePins.Contains("string.IsNullOrWhiteSpace(candidateId)", subnet);
    }

    [Fact]
    public void Create_UsesTypeItemNameThenDeviceNameForCreateWithItem()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkDeviceCreator.cs"
        );
        var normalizedSource = Regex.Replace(source, @"\s+", " ");
        SourcePins.Contains("var devices = project.Devices;", normalizedSource);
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
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkDeviceCreator.cs"
        );
        SourcePins.Contains(
            "NetworkPostconditionChecks.SelectCreatedItem(device.DeviceItems.Cast<DeviceItem>()",
            source
        );
    }

    [Fact]
    public void SelectCreatedItem_HeadModuleWithSameNamedChild_SelectsTopLevelItem()
    {
        // ET200SP shape: the child sub-item repeats the head module name; children are never searched.
        var head = new TopLevelItem("MCP_Test_IM");
        var selected = NetworkPostconditionChecks.SelectCreatedItem(
            new[] { new TopLevelItem("Rack_0"), head },
            item => item.Name,
            "MCP_Test_IM"
        );
        Assert.Same(head, selected);
    }

    [Fact]
    public void SelectCreatedItem_DuplicateTopLevelName_IsNotUnique()
    {
        var selected = NetworkPostconditionChecks.SelectCreatedItem(
            new[] { new TopLevelItem("IM"), new TopLevelItem("IM") },
            item => item.Name,
            "IM"
        );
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
            new[] { new TopLevelItem(siblingName), head },
            item => item.Name,
            "IM"
        );
        Assert.Same(head, selected);
    }

    private sealed record TopLevelItem(string? Name);
}
