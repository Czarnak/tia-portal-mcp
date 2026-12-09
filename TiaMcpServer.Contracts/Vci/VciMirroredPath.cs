using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Project;

namespace TiaMcpServer.Contracts.Vci;

public sealed class VciFileKey : IEquatable<VciFileKey>
{
    public VciFileKey(string directory, string fileName)
    {
        Directory = "\\" + directory.Replace('/', '\\').Trim('\\');
        FileName = fileName;
    }

    public string Directory { get; init; }
    public string FileName { get; init; }

    // Keep engineering-name boundaries so a separator in a name cannot become a valid directory.
    internal IReadOnlyList<string>? MirroredSegments { get; set; }

    public static VciFileKey FromMapping(
        string workspaceRoot,
        string directoryPath,
        string fileName
    )
    {
        var root = WindowsPath.TrimEndingSeparators(WindowsPath.GetFullPath(workspaceRoot));
        var directory = WindowsPath.TrimEndingSeparators(WindowsPath.GetFullPath(directoryPath));
        if (!VciPathPolicy.IsContained(root, directory))
            throw new ArgumentException(
                "Mapping directory must be inside the workspace root.",
                nameof(directoryPath)
            );
        return new VciFileKey(directory.Substring(root.Length), fileName);
    }

    public bool Equals(VciFileKey? other) =>
        other is not null
        && StringComparer.OrdinalIgnoreCase.Equals(Directory, other.Directory)
        && StringComparer.OrdinalIgnoreCase.Equals(FileName, other.FileName);

    public override bool Equals(object? obj) => Equals(obj as VciFileKey);

    public override int GetHashCode() =>
        unchecked(
            StringComparer.OrdinalIgnoreCase.GetHashCode(Directory) * 397
            ^ StringComparer.OrdinalIgnoreCase.GetHashCode(FileName)
        );
}

public static class VciMirroredPath
{
    public const int MaxExtensionLength = 8;

    // Observed V21 device types: a generic PC station is "System:Device.PC" and an IPC is "OrderNumber:<ipc>//Device";
    // hardware stations are "System:Device.<family>" and a Unified panel has none.
    // ponytail: type-pattern rule from observed devices; an unrecognized PC family gets the hardware layout.
    public static bool IsPcStation(string? deviceTypeIdentifier) =>
        deviceTypeIdentifier == "System:Device.PC"
        || (deviceTypeIdentifier?.EndsWith("//Device", StringComparison.Ordinal) ?? false);

    public static VciFileKey Build(
        string? relativeDirectory,
        IReadOnlyList<ProjectTreeSelectorSegment> leafPath,
        bool isPcStation
    )
    {
        VciScope.Validate(leafPath);
        if (
            leafPath is null
            || leafPath.Count == 0
            || !VciScope.IsLeaf(leafPath[leafPath.Count - 1].NodeType)
        )
            throw ProjectTreeSelectionException.Invalid(
                "A mirrored path requires a leaf selector."
            );
        var syntax = VciPathPolicy.ValidateRelativeSyntax(relativeDirectory);
        if (!syntax.IsValid)
            throw new ArgumentException(syntax.Reason, nameof(relativeDirectory));

        var names = new List<string>();
        if (!string.IsNullOrEmpty(relativeDirectory))
            names.AddRange(
                relativeDirectory!.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)
            );
        // Mirror the UI project tree: a PC station shows station and software; a hardware station
        // shows only its PLC, and a Unified panel only its device.
        var isHmi = leafPath[1].NodeType == VciScope.HmiSoftware;
        if (isPcStation || isHmi)
            names.Add(leafPath[0].Name);
        if (isPcStation || !isHmi)
            names.Add(leafPath[1].Name);
        names.Add(VciScope.CategoryFor(leafPath[isHmi ? 1 : 2].NodeType));
        for (var i = isHmi ? 2 : 3; i < leafPath.Count - 1; i++)
            names.Add(leafPath[i].Name);
        var leafName = leafPath[leafPath.Count - 1].Name;
        return new VciFileKey(string.Join("\\", names), leafName)
        {
            MirroredSegments = names.Concat(new[] { leafName }).ToArray(),
        };
    }

    public static string? FirstProblem(string rootPath, VciFileKey key, string format)
    {
        var segments =
            key.MirroredSegments
            ?? key.Directory.TrimStart('\\')
                .Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries)
                .Concat(new[] { key.FileName })
                .ToArray();
        // Directory segments are created by the writer and keep every rule; the leaf is left to Portal
        // except for the directory boundary and alternate-stream characters (containment).
        for (var i = 0; i < segments.Count - 1; i++)
        {
            var segment = segments[i];
            if (
                string.IsNullOrWhiteSpace(segment)
                || segment.IndexOfAny(WindowsPath.GetInvalidFileNameChars()) >= 0
                || segment.EndsWith(".", StringComparison.Ordinal)
                || segment.EndsWith(" ", StringComparison.Ordinal)
                || IsReserved(segment)
            )
                return "Name is not representable: " + segment;
        }
        var leaf = segments[segments.Count - 1];
        if (leaf.IndexOfAny(LeafBoundaryChars) >= 0)
            return "Name is not representable: " + leaf;
        // String concatenation, never Path.Combine/GetFullPath: net48 throws on '"', '<', '>' and '|' in a leaf name.
        var parts = new[]
        {
            rootPath.TrimEnd('\\', '/'),
            key.Directory.Trim('\\'),
            key.FileName,
        }.Where(part => part.Length > 0);
        return string.Join("\\", parts).Length + ExtensionReserve(format) > 259
            ? "Mirrored path exceeds 259 characters: " + key.FileName
            : null;
    }

    private static readonly char[] LeafBoundaryChars = { '\\', '/', ':' };

    internal static int ExtensionReserve(string format) =>
        string.Equals(format, "SimaticML", StringComparison.OrdinalIgnoreCase)
            ? 4
            : MaxExtensionLength;

    private static bool IsReserved(string name)
    {
        var stem = name.Split('.')[0];
        return new[] { "CON", "PRN", "AUX", "NUL", "CLOCK$" }.Contains(
                stem,
                StringComparer.OrdinalIgnoreCase
            )
            || (
                stem.Length == 4
                && (
                    stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                    || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)
                )
                && stem[3] >= '1'
                && stem[3] <= '9'
            );
    }
}
