using TiaMcpServer.Contracts.Plc;

namespace TiaMcpServer.Plc;

/// <summary>Compares requested type addresses before any live PLC identity is available.</summary>
public static class PlcTypeKey
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public static bool SameType(string earlierTypePath, string laterTypePath)
    {
        PlcTypeAddress earlier;
        PlcTypeAddress later;
        try
        {
            earlier = PlcTypeAddress.Parse(earlierTypePath);
            later = PlcTypeAddress.Parse(laterTypePath);
        }
        catch (ArgumentException)
        {
            // Field validation reports malformed paths. They cannot establish a relationship.
            return false;
        }

        if (
            earlier.PlcName is not null
            && later.PlcName is not null
            && !Names.Equals(earlier.PlcName, later.PlcName)
        )
            return false;

        return Names.Equals(earlier.TypeName, later.TypeName)
            && (
                !earlier.IsDeterministic
                || !later.IsDeterministic
                || Names.Equals(earlier.UnitName, later.UnitName)
                    && earlier.FolderPath.SequenceEqual(later.FolderPath, Names)
            );
    }
}
