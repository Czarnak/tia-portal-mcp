using TiaMcpServer.Contracts.Plc;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class PlcTypeAddressTests
{
    [Fact]
    public void Bare_name_is_non_deterministic_with_no_plc()
    {
        var address = PlcTypeAddress.Parse("AnalogInputSettings");

        Assert.Null(address.PlcName);
        Assert.Null(address.UnitName);
        Assert.Empty(address.FolderPath);
        Assert.Equal("AnalogInputSettings", address.TypeName);
        Assert.False(address.IsDeterministic);
    }

    [Fact]
    public void Plc_and_name_is_non_deterministic_with_a_plc()
    {
        var address = PlcTypeAddress.Parse("PLC_1/AnalogInputSettings");

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Null(address.UnitName);
        Assert.Empty(address.FolderPath);
        Assert.Equal("AnalogInputSettings", address.TypeName);
        Assert.False(address.IsDeterministic);
    }

    [Fact]
    public void Types_segment_makes_the_address_deterministic()
    {
        var address = PlcTypeAddress.Parse("PLC_1/Types/AnalogInputSettings");

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Null(address.UnitName);
        Assert.Empty(address.FolderPath);
        Assert.Equal("AnalogInputSettings", address.TypeName);
        Assert.True(address.IsDeterministic);
    }

    [Fact]
    public void Nested_folders_under_Types_are_captured_in_order()
    {
        var address = PlcTypeAddress.Parse("PLC_1/Types/Sensors/Analog/AnalogInputSettings");

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Equal(new[] { "Sensors", "Analog" }, address.FolderPath);
        Assert.Equal("AnalogInputSettings", address.TypeName);
        Assert.True(address.IsDeterministic);
    }

    [Fact]
    public void Software_unit_path_captures_the_unit_name()
    {
        var address = PlcTypeAddress.Parse(
            "PLC_1/Units/DriveUnit/Types/Sensors/AnalogInputSettings"
        );

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Equal("DriveUnit", address.UnitName);
        Assert.True(address.UsesSoftwareUnit);
        Assert.Equal(new[] { "Sensors" }, address.FolderPath);
        Assert.Equal("AnalogInputSettings", address.TypeName);
        Assert.True(address.IsDeterministic);
    }

    [Fact]
    public void Types_segment_is_matched_case_insensitively()
    {
        var address = PlcTypeAddress.Parse("PLC_1/types/AnalogInputSettings");

        Assert.True(address.IsDeterministic);
        Assert.Equal("AnalogInputSettings", address.TypeName);
    }

    [Fact]
    public void Segments_are_trimmed()
    {
        var address = PlcTypeAddress.Parse(" PLC_1 / Types / AnalogInputSettings ");

        Assert.Equal("PLC_1", address.PlcName);
        Assert.Equal("AnalogInputSettings", address.TypeName);
    }

    [Fact]
    public void Round_trips_through_ToDisplayPath()
    {
        var address = PlcTypeAddress.Parse(
            "PLC_1/Units/DriveUnit/Types/Sensors/AnalogInputSettings"
        );

        Assert.Equal(
            "PLC_1/Units/DriveUnit/Types/Sensors/AnalogInputSettings",
            address.ToDisplayPath()
        );
    }

    [Fact]
    public void Non_deterministic_display_path_omits_the_Types_segment()
    {
        var address = PlcTypeAddress.Parse("PLC_1/AnalogInputSettings");

        Assert.Equal("PLC_1/AnalogInputSettings", address.ToDisplayPath());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_path_is_rejected(string input)
    {
        Assert.Throws<ArgumentException>(() => PlcTypeAddress.Parse(input));
    }

    [Fact]
    public void Empty_segment_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => PlcTypeAddress.Parse("PLC_1//AnalogInputSettings"));
    }

    [Fact]
    public void Types_segment_with_no_type_name_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => PlcTypeAddress.Parse("PLC_1/Types"));
    }

    [Fact]
    public void A_blocks_path_is_rejected_because_it_is_not_a_type_path()
    {
        var ex = Assert.Throws<ArgumentException>(() => PlcTypeAddress.Parse("PLC_1/Blocks/Main"));

        Assert.Contains("Types", ex.Message);
    }

    [Theory]
    [InlineData("A%2FB", "A/B")]
    [InlineData("A%2fB", "A/B")]
    [InlineData("PII - M%2FV FW1.04", "PII - M/V FW1.04")]
    [InlineData("A %2F B", "A / B")]
    [InlineData("A%2FB%2FC", "A/B/C")]
    [InlineData("A%252FB", "A%2FB")]
    [InlineData("A%2525", "A%25")]
    [InlineData("100%", "100%")]
    [InlineData("A%41%20B", "A%41%20B")]
    public void Only_an_escaped_slash_or_percent_is_decoded(string segment, string expected)
    {
        var address = PlcTypeAddress.Parse("PLC_1/Types/" + segment);

        Assert.Equal(expected, address.TypeName);
        Assert.Empty(address.FolderPath);
        Assert.True(address.IsDeterministic);
        Assert.Equal(expected, PlcTypeAddress.Parse(address.ToDisplayPath()).TypeName);
    }

    [Fact]
    public void Every_segment_is_decoded_and_displayed_escaped()
    {
        const string path = "PLC%2F1/Units/U%2F1/Types/F%2F1/T%2F1";

        var address = PlcTypeAddress.Parse(path);

        Assert.Equal("PLC/1", address.PlcName);
        Assert.Equal("U/1", address.UnitName);
        Assert.Equal(new[] { "F/1" }, address.FolderPath);
        Assert.Equal("T/1", address.TypeName);
        Assert.Equal(path, address.ToDisplayPath());
    }

    [Fact]
    public void An_unescaped_slash_still_separates_a_folder_from_the_type()
    {
        var address = PlcTypeAddress.Parse("PLC_1/Types/A/B");

        Assert.Equal(new[] { "A" }, address.FolderPath);
        Assert.Equal("B", address.TypeName);
    }

    [Theory]
    [InlineData("100%")]
    [InlineData("A%41")]
    public void Names_without_an_escape_keep_their_display_path(string name) =>
        Assert.Equal(
            "PLC_1/Types/" + name,
            PlcTypeAddress.Parse("PLC_1/Types/" + name).ToDisplayPath()
        );

    [Fact]
    public void Every_name_survives_the_display_path()
    {
        // All names of up to five characters over the ones the escapes are built from.
        const string alphabet = "%/25Ff";
        var names = new List<string> { "" };
        for (var start = 0; names[start].Length < 5; start++)
            names.AddRange(alphabet.Select(c => names[start] + c));

        foreach (var name in names.Skip(1))
        {
            // Spells the name with every special character escaped, whether it needs it or not.
            var spelled = name.Replace("%", "%25").Replace("/", "%2F");
            var address = PlcTypeAddress.Parse("PLC_1/Types/" + spelled);
            Assert.Equal(name, address.TypeName);
            Assert.Equal(name, PlcTypeAddress.Parse(address.ToDisplayPath()).TypeName);
        }
    }

    [Theory]
    [InlineData("PLC_1/Types/A%2FB", true)]
    [InlineData("PLC_1/Types/A%2fB", true)]
    [InlineData("PLC_1/Types/A%252FB", true)]
    [InlineData("PLC_1/Types/A/B", false)]
    [InlineData("PLC_1/Types/100%", false)]
    public void Escapes_are_detected(string path, bool expected) =>
        Assert.Equal(expected, PlcTypeAddress.ContainsEscape(path));
}
