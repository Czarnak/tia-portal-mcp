using TiaMcpServer.Plc;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public sealed class PlcTypeKeyTests
{
    [Theory]
    [InlineData("PLC/Types/T", "PLC/Types/T", true)]
    [InlineData("PLC/Types/T", "PLC/Types/Folder/T", false)]
    [InlineData("PLC/Types/Folder/T", "PLC/Types/Other/T", false)]
    [InlineData("PLC/Types/Folder/T", "T", true)]
    [InlineData("PLC/T", "PLC/Types/Folder/T", true)]
    [InlineData("PLC/T", "Station/Types/Folder/T", false)]
    [InlineData("PLC/Types/Folder/T", "Station/Types/Folder/T", false)]
    [InlineData("PLC/Types/Folder/T", "DifferentName", false)]
    [InlineData("PLC/Units/U/Types/Folder/T", "plc/units/u/types/folder/t", true)]
    [InlineData("PLC/Units/U/Types/T", "PLC/Units/Other/Types/T", false)]
    [InlineData("PLC/Units/U/Types/T", "PLC/Types/T", false)]
    [InlineData("PLC/Types/T", "PLC//Types/T", false)]
    public void SameType_MatchesTheSelectorScope(string earlier, string later, bool expected)
    {
        Assert.Equal(expected, PlcTypeKey.SameType(earlier, later));
        Assert.Equal(expected, PlcTypeKey.SameType(later, earlier));
    }
}
