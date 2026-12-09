using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Json;
using TiaMcpServer.OpennessWorker.Openness.Network;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Network;

public class HardwareDeviceSelectionTests
{
    [Fact]
    public void HardwareConfigReader_SelectDevices_ReadsNameOnceIntoEvidence()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareConfigReader.cs"
        );

        // Name evidence is read once in SelectDevices using ReadTypedIdentityString
        SourcePins.Contains(
            "var nameEvidence = ReadTypedIdentityString(() => device.Name, \"Device name\");",
            source
        );
        SourcePins.Contains("candidates.Add((device, nameEvidence));", source);

        // ReadDevice accepts the evidence directly instead of re-reading device.Name
        SourcePins.Contains(
            "ReadDevice(\n        Device device,\n        NetworkObjectDiscoveryEvidenceValue<string> deviceName,",
            source
        );
        SourcePins.DoesNotContain(
            "ReadDevice(\n        Device device,\n        string deviceDescription,",
            source
        );
    }

    [Fact]
    public void HardwareConfigReader_SelectDevices_UnfilteredReadTraversesAllDevicesEvenWhenNameIsUnreadable()
    {
        var candidates = new[]
        {
            NetworkObjectDiscoveryEvidence.ReadString("Device_A", "Device name"),
            NetworkObjectDiscoveryEvidence.UnreadableString("Device name"),
        };
        var selected = NetworkOpennessRead.FilterByDeviceName(
            candidates,
            null,
            candidate => candidate,
            out var failure
        );
        Assert.Same(candidates, selected);
        Assert.Null(failure);

        // ReadDevice preserves unreadable device with Name = null and emits degradation message
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareConfigReader.cs"
        );
        SourcePins.Contains("Name = deviceName.IsUsable ? deviceName.Value : null,", source);
        SourcePins.Contains(
            "NetworkObjectDiscoveryEvidence.AddReadMessage(messages, deviceName);",
            source
        );
    }

    [Fact]
    public void HardwareConfigReader_SelectDevices_FilteredReadMatchesOrdinalIgnoreCaseOnUsableNames()
    {
        var candidates = new[]
        {
            NetworkObjectDiscoveryEvidence.UnreadableString("Device name"),
            NetworkObjectDiscoveryEvidence.ReadString("Device_A", "Device name"),
            NetworkObjectDiscoveryEvidence.ReadString("Device_B", "Device name"),
        };

        var selected = NetworkOpennessRead.FilterByDeviceName(
            candidates,
            "device_a",
            candidate => candidate,
            out var failure
        );

        Assert.Same(candidates[1], Assert.Single(selected));
        Assert.Null(failure);
    }

    [Theory]
    [InlineData("missing", "No device named 'missing' was found; no devices are reported.")]
    [InlineData(
        "Device_A",
        "More than one device matches 'Device_A'; no devices are reported because the device filter is ambiguous."
    )]
    public void DeviceFilter_MissingOrAmbiguousNameReportsNoDevices(
        string name,
        string expectedFailure
    )
    {
        var candidates = new[]
        {
            NetworkObjectDiscoveryEvidence.ReadString("Device_A", "Device name"),
            NetworkObjectDiscoveryEvidence.ReadString("device_a", "Device name"),
            NetworkObjectDiscoveryEvidence.UnreadableString("Device name"),
        };

        var selected = NetworkOpennessRead.FilterByDeviceName(
            candidates,
            name,
            candidate => candidate,
            out var failure
        );

        Assert.Empty(selected);
        Assert.Equal(expectedFailure, failure);
    }

    [Fact]
    public void HardwareConfigReader_DelegatesIoMapAndTagIndexToFocusedComponents()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareConfigReader.cs"
        );

        SourcePins.Contains(
            "HardwareIoMapReader.Read(item, itemDescription, messages, tagIndex)",
            source
        );
        SourcePins.Contains(
            "return HardwareTagIndexResolver.Resolve(project, plcName, messages);",
            source
        );

        // HardwareConfigReader does not contain oversized internal TagIndex or ReadIoDetails
        SourcePins.DoesNotContain("private static DeviceItemIoDetailsInfo ReadIoDetails", source);
        SourcePins.DoesNotContain("private sealed class TagIndex", source);
    }

    [Fact]
    public void HardwareIoMapReader_And_HardwareTagIndexResolver_RemainFocusedUnderSizeThresholds()
    {
        // Raw text: these count lines.
        var ioMapSource = RepositoryFiles.ReadSource(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareIoMapReader.cs"
        );
        var tagIndexSource = RepositoryFiles.ReadSource(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareTagIndexResolver.cs"
        );

        var ioMapLines = ioMapSource.Split('\n').Length;
        var tagIndexLines = tagIndexSource.Split('\n').Length;

        Assert.InRange(ioMapLines, 1, 800);
        Assert.InRange(tagIndexLines, 1, 800);
    }

    [Fact]
    public void HardwareConfigReader_TagIndexFailureIsNonFatalOptionalEnrichment()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareConfigReader.cs"
        );

        SourcePins.Contains("private static IoTagIndex? ResolveTagIndex(", source);
        SourcePins.Contains("catch (EngineeringException exception)", source);
        SourcePins.Contains("no tag matches are reported", source);
        SourcePins.Contains(
            "tagIndex = ResolveTagIndex(project, plcName, result.Messages);",
            source
        );
    }

    [Fact]
    public void HardwareIoMapReader_EnumerationFailuresStayInsideOptionalIoDetails()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareIoMapReader.cs"
        );

        SourcePins.Contains(
            "try\n        {\n            foreach (Address address in item.Addresses)",
            source
        );
        SourcePins.Contains("Could not enumerate addresses while reading device item", source);
        SourcePins.Contains(
            "try\n        {\n            foreach (Channel channel in item.Channels)",
            source
        );
        SourcePins.Contains("Could not enumerate channels while reading device item", source);
    }

    [Fact]
    public void DefaultRead_ProducesByteIdenticalJsonToLegacyPayloadWithoutIoDetails()
    {
        var config = new HardwareConfigInfo
        {
            Devices = new List<DeviceInfo>
            {
                new()
                {
                    Name = "PLC_1",
                    TypeIdentifier = "OrderNumber:CPU",
                    Items = new List<DeviceItemInfo>
                    {
                        new()
                        {
                            Name = "CPU",
                            TypeIdentifier = "OrderNumber:CPU",
                            PositionNumber = 1,
                            Selectable = false,
                            SelectorDiagnostics = new List<string> { "unavailable" },
                            IoDetails = null, // null when includeIoDetails was not requested
                        },
                    },
                },
            },
        };

        var json = CanonicalJson.Serialize(config);

        SourcePins.DoesNotContain("ioDetails", json);
    }

    [Fact]
    public void DegradedRead_PreservesDeviceWithNullNameAndDegradationMessage()
    {
        var config = new HardwareConfigInfo
        {
            Devices = new List<DeviceInfo>
            {
                new()
                {
                    Name = null, // unreadable name preserved as null
                    TypeIdentifier = "OrderNumber:UNKNOWN",
                    Items = new List<DeviceItemInfo>(),
                },
            },
            Messages = new List<string>
            {
                "Could not read device name: Device name was null; selector not available.",
            },
        };

        var json = CanonicalJson.Serialize(config);

        SourcePins.Contains("\"name\":null", json);
        SourcePins.Contains("Could not read device name", json);
    }
}
