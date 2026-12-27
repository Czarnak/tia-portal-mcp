using System.Text.RegularExpressions;

namespace TiaMcpServer.Contracts.Plc;

/// <summary>
/// A path to a PLC data type (UDT), parsed into the parts needed to walk a live project.
///
/// <para>
/// Deliberately mirrors <see cref="BlockAddress"/>: same field shape, same deterministic /
/// non-deterministic distinction, same trimming rules.
/// </para>
///
/// <para>
/// Unlike a block path, a type path can name an object whose name contains '/': inside a segment,
/// <c>%2F</c> is a slash and <c>%25</c> a percent sign (any case). Every other '%' is literal, so
/// this is not URL decoding. The parsed parts hold real names; a path built from them must go
/// through <see cref="ToDisplayPath"/> or escape each name with <see cref="EscapeSegment"/>.
/// </para>
/// </summary>
public sealed class PlcTypeAddress
{
    private const string TypesSegment = "Types";
    private const string UnitsSegment = "Units";
    private const RegexOptions EscapeOptions =
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private PlcTypeAddress(
        string? plcName,
        string? unitName,
        IReadOnlyList<string> folderPath,
        string typeName,
        bool isDeterministic
    )
    {
        PlcName = plcName;
        UnitName = unitName;
        FolderPath = folderPath;
        TypeName = typeName;
        IsDeterministic = isDeterministic;
    }

    public string? PlcName { get; }

    public string? UnitName { get; }

    public IReadOnlyList<string> FolderPath { get; }

    public string TypeName { get; }

    public bool IsDeterministic { get; }

    public bool UsesSoftwareUnit => UnitName is not null;

    public static PlcTypeAddress Parse(string typePath) => Parse(typePath, trimSegments: true);

    /// <summary>
    /// A worker path contains the exact names returned by Portal, including any surrounding
    /// spaces. Trimming those names could merge two different groups in the execution ledger.
    /// </summary>
    public static PlcTypeAddress ParseCanonical(string typePath)
    {
        var address = Parse(typePath, trimSegments: false);
        if (!address.IsDeterministic || address.ToDisplayPath() != typePath)
            throw new ArgumentException("Expected a canonical PLC type path.", nameof(typePath));
        return address;
    }

    private static PlcTypeAddress Parse(string typePath, bool trimSegments)
    {
        if (string.IsNullOrWhiteSpace(typePath))
        {
            throw new ArgumentException("Type path is required.", nameof(typePath));
        }

        var segments = SplitSegments(typePath, trimSegments);

        if (segments.Count == 1)
        {
            return new PlcTypeAddress(
                plcName: null,
                unitName: null,
                folderPath: Array.Empty<string>(),
                typeName: segments[0],
                isDeterministic: false
            );
        }

        if (segments.Count == 2 && !IsReservedSegment(segments[1]))
        {
            return new PlcTypeAddress(
                plcName: segments[0],
                unitName: null,
                folderPath: Array.Empty<string>(),
                typeName: segments[1],
                isDeterministic: false
            );
        }

        if (segments.Count >= 3 && IsSegment(segments[1], TypesSegment))
        {
            return FromTypeSegments(segments[0], unitName: null, segments, startIndex: 2);
        }

        if (
            segments.Count >= 5
            && IsSegment(segments[1], UnitsSegment)
            && IsSegment(segments[3], TypesSegment)
        )
        {
            return FromTypeSegments(segments[0], segments[2], segments, startIndex: 4);
        }

        throw new ArgumentException(
            "Type path must be 'TypeName', 'PLC/TypeName', 'PLC/Types/.../TypeName', or "
                + "'PLC/Units/Unit/Types/.../TypeName'.",
            nameof(typePath)
        );
    }

    /// <summary>
    /// Encodes one raw name. Protect literal escape sequences before introducing slash escapes.
    /// </summary>
    public static string EscapeSegment(string name) =>
        Regex.Replace(name, "%(?=2F|25)", "%25", EscapeOptions).Replace("/", "%2F");

    /// <summary>The canonical type root for raw PLC and optional software unit names.</summary>
    public static string RootPath(string plcName, string? unitName = null) =>
        unitName is null
            ? $"{EscapeSegment(plcName)}/Types"
            : $"{EscapeSegment(plcName)}/Units/{EscapeSegment(unitName)}/Types";

    public string ToDisplayPath()
    {
        if (IsDeterministic)
            return ToDeterministicPath(PlcName!);
        return PlcName is null
            ? EscapeSegment(TypeName)
            : $"{EscapeSegment(PlcName)}/{EscapeSegment(TypeName)}";
    }

    /// <summary>Renders this path under the resolved PLC, treating a short group path as root-relative.</summary>
    public string ToDeterministicPath(string plcName) =>
        RootPath(plcName, UnitName)
        + "/"
        + string.Join("/", FolderPath.Append(TypeName).Select(EscapeSegment));

    private static PlcTypeAddress FromTypeSegments(
        string plcName,
        string? unitName,
        IReadOnlyList<string> segments,
        int startIndex
    )
    {
        if (startIndex >= segments.Count)
        {
            throw new ArgumentException("Type path is missing a type name.", nameof(segments));
        }

        var folders = new List<string>();
        for (int i = startIndex; i < segments.Count - 1; i++)
        {
            folders.Add(segments[i]);
        }

        return new PlcTypeAddress(
            plcName,
            unitName,
            folders.AsReadOnly(),
            segments[segments.Count - 1],
            isDeterministic: true
        );
    }

    private static List<string> SplitSegments(string typePath, bool trimSegments)
    {
        var result = new List<string>();
        foreach (var rawSegment in typePath.Split('/'))
        {
            var segment = trimSegments ? rawSegment.Trim() : rawSegment;
            if (string.IsNullOrWhiteSpace(segment))
            {
                throw new ArgumentException(
                    "Type path cannot contain empty segments.",
                    nameof(typePath)
                );
            }

            // One pass, so "%252F" is the literal name part "%2F" and not a slash.
            result.Add(
                Regex.Replace(
                    segment,
                    "%(2F|25)",
                    match => match.Value == "%25" ? "%" : "/",
                    EscapeOptions
                )
            );
        }

        return result;
    }

    private static bool IsSegment(string segment, string expected) =>
        string.Equals(segment, expected, StringComparison.OrdinalIgnoreCase);

    private static bool IsReservedSegment(string segment) =>
        IsSegment(segment, TypesSegment) || IsSegment(segment, UnitsSegment);
}
