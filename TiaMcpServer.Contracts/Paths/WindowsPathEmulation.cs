using System.Text;

namespace TiaMcpServer.Contracts.Paths;

/// <summary>
/// Windows path rules for off-Windows tests; product code uses <see cref="WindowsPath"/>.
/// Pure string logic, the same on every OS, modelled on .NET 10's Windows <see cref="Path"/>:
/// drive-absolute (<c>C:\x</c>), UNC (<c>\\server\share\x</c>), drive-relative (<c>C:x</c>) and
/// rooted-without-drive (<c>\x</c>) forms, with both <c>\</c> and <c>/</c> as separators.
/// Device paths (<c>\\?\</c>, <c>\\.\</c>) are outside the emulation and pass through
/// <see cref="GetFullPath"/> unchanged. <c>WindowsPathParityTests</c> compares every member
/// with the real BCL on Windows.
/// </summary>
public static class WindowsPathEmulation
{
    private static readonly char[] InvalidFileNameChars = CreateInvalidFileNameChars();
    private static readonly char[] InvalidPathChars = CreateInvalidPathChars();

    public static char[] GetInvalidFileNameChars() => (char[])InvalidFileNameChars.Clone();

    public static char[] GetInvalidPathChars() => (char[])InvalidPathChars.Clone();

    public static bool IsPathRooted(string? path) =>
        path is { Length: > 0 }
        && (IsSeparator(path[0]) || (path.Length >= 2 && path[1] == ':' && IsDriveLetter(path[0])));

    /// <summary>The BCL rule: two leading separators (UNC or device), or drive letter, colon, separator.</summary>
    public static bool IsPathFullyQualified(string path)
    {
        if (path is null)
            throw new ArgumentNullException(nameof(path));
        if (path.Length < 2)
            return false;
        if (IsSeparator(path[0]))
            return path[1] == '?' || IsSeparator(path[1]);
        return path.Length >= 3 && path[1] == ':' && IsSeparator(path[2]) && IsDriveLetter(path[0]);
    }

    public static string? GetPathRoot(string? path)
    {
        if (path is null || IsEffectivelyEmpty(path))
            return null;
        return NormalizeSeparators(path.Substring(0, RootLength(path)));
    }

    public static string? GetDirectoryName(string? path)
    {
        if (path is null || IsEffectivelyEmpty(path))
            return null;
        var root = RootLength(path);
        var end = path.Length;
        if (end <= root)
            return null;
        while (end > root && !IsSeparator(path[end - 1]))
            end--;
        while (end > root && IsSeparator(path[end - 1]))
            end--;
        return NormalizeSeparators(path.Substring(0, end));
    }

    public static string? GetFileName(string? path)
    {
        if (path is null)
            return null;
        var root = RootLength(path);
        var lastSeparator = path.LastIndexOfAny(new[] { '\\', '/' });
        return path.Substring(lastSeparator < root ? root : lastSeparator + 1);
    }

    public static string? GetExtension(string? path)
    {
        if (path is null)
            return null;
        for (var i = path.Length - 1; i >= 0; i--)
        {
            var c = path[i];
            if (c == '.')
                return i == path.Length - 1 ? string.Empty : path.Substring(i);
            if (IsSeparator(c))
                break;
        }

        return string.Empty;
    }

    public static string? GetFileNameWithoutExtension(string? path)
    {
        var name = GetFileName(path);
        if (name is null)
            return null;
        var dot = name.LastIndexOf('.');
        return dot < 0 ? name : name.Substring(0, dot);
    }

    public static string Combine(string path1, string path2)
    {
        if (path1 is null)
            throw new ArgumentNullException(nameof(path1));
        if (path2 is null)
            throw new ArgumentNullException(nameof(path2));
        if (path2.Length == 0)
            return path1;
        if (path1.Length == 0 || IsPathRooted(path2))
            return path2;
        return IsSeparator(path1[path1.Length - 1]) ? path1 + path2 : path1 + "\\" + path2;
    }

    /// <summary>
    /// Normalises a fully qualified path: separators become <c>\</c>, empty and <c>.</c> segments
    /// go, <c>..</c> pops but never above the root, trailing dots and spaces leave the final
    /// segment, and a trailing separator survives. A path that Windows would resolve against the
    /// working directory or a drive's current directory throws <see cref="ArgumentException"/>,
    /// because that state does not exist off Windows.
    /// </summary>
    public static string GetFullPath(string path)
    {
        if (path is null)
            throw new ArgumentNullException(nameof(path));
        if (path.IndexOf('\0') >= 0)
            throw new ArgumentException("Null character in path.", nameof(path));
        if (IsDevicePath(path))
            return path;
        if (!IsPathFullyQualified(path))
        {
            throw new ArgumentException(
                "A Windows path that is not fully qualified cannot be resolved off Windows.",
                nameof(path)
            );
        }

        var rootLength = RootLength(path);
        var root = NormalizeSeparators(path.Substring(0, rootLength));
        var segments = new List<string>();
        foreach (var segment in path.Substring(rootLength).Split('\\', '/'))
        {
            if (segment.Length == 0 || segment == ".")
                continue;
            if (segment == "..")
            {
                if (segments.Count > 0)
                    segments.RemoveAt(segments.Count - 1);
                continue;
            }

            // "If a segment ends in a single period, that period is removed"; runs of three or
            // more periods are valid names and stay (Microsoft, "File path formats on Windows").
            segments.Add(
                IsAllPeriods(segment) || !EndsInSinglePeriod(segment)
                    ? segment
                    : segment.Substring(0, segment.Length - 1)
            );
        }

        // "If the path doesn't end in a separator, all trailing periods and spaces are removed."
        if (
            segments.Count > 0
            && !IsSeparator(path[path.Length - 1])
            && !IsAllPeriods(segments[segments.Count - 1])
        )
        {
            var last = segments[segments.Count - 1].TrimEnd('.', ' ');
            if (last.Length == 0)
                segments.RemoveAt(segments.Count - 1);
            else
                segments[segments.Count - 1] = last;
        }

        var builder = new StringBuilder(root);
        if (
            !root.EndsWith("\\", StringComparison.Ordinal)
            && (segments.Count > 0 || path.Length > rootLength)
        )
        {
            builder.Append('\\');
        }

        builder.Append(string.Join("\\", segments));
        if (segments.Count > 0 && IsSeparator(path[path.Length - 1]))
            builder.Append('\\');
        return builder.ToString();
    }

    private static bool IsSeparator(char c) => c == '\\' || c == '/';

    private static bool IsDriveLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsAllPeriods(string segment) => segment.All(c => c == '.');

    private static bool EndsInSinglePeriod(string segment) =>
        segment.Length >= 2
        && segment[segment.Length - 1] == '.'
        && segment[segment.Length - 2] != '.';

    private static bool IsEffectivelyEmpty(string path) =>
        path.Length == 0 || path.All(c => c == ' ');

    private static bool IsDevicePath(string path) =>
        path.Length >= 4
        && IsSeparator(path[0])
        && IsSeparator(path[1])
        && (path[2] == '?' || path[2] == '.')
        && IsSeparator(path[3]);

    /// <summary>Length of the root: <c>\\server\share</c>, <c>C:\</c>, <c>C:</c>, <c>\</c> or 0.</summary>
    private static int RootLength(string path)
    {
        if (path.Length >= 2 && IsSeparator(path[0]) && IsSeparator(path[1]))
        {
            if (IsDevicePath(path))
                return 4;
            var serverEnd = IndexOfSeparator(path, 2);
            if (serverEnd < 0)
                return path.Length;
            var shareEnd = IndexOfSeparator(path, serverEnd + 1);
            return shareEnd < 0 ? path.Length : shareEnd;
        }

        if (path.Length >= 1 && IsSeparator(path[0]))
            return 1;
        if (path.Length >= 2 && path[1] == ':' && IsDriveLetter(path[0]))
        {
            return path.Length >= 3 && IsSeparator(path[2]) ? 3 : 2;
        }

        return 0;
    }

    private static int IndexOfSeparator(string path, int start)
    {
        for (var i = start; i < path.Length; i++)
        {
            if (IsSeparator(path[i]))
                return i;
        }

        return -1;
    }

    /// <summary><c>/</c> becomes <c>\</c> and repeated separators collapse, except a leading UNC pair.</summary>
    private static string NormalizeSeparators(string path)
    {
        var builder = new StringBuilder(path.Length);
        for (var i = 0; i < path.Length; i++)
        {
            var c = path[i];
            if (!IsSeparator(c))
            {
                builder.Append(c);
                continue;
            }

            if (i > 1 && IsSeparator(path[i - 1]))
                continue;
            builder.Append('\\');
        }

        return builder.ToString();
    }

    private static char[] CreateInvalidFileNameChars()
    {
        var chars = new List<char> { '"', '<', '>', '|', ':', '*', '?', '\\', '/' };
        for (var c = 0; c < 32; c++)
            chars.Add((char)c);
        return chars.ToArray();
    }

    private static char[] CreateInvalidPathChars()
    {
        var chars = new List<char> { '|' };
        for (var c = 0; c < 32; c++)
            chars.Add((char)c);
        return chars.ToArray();
    }
}
