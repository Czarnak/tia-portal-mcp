using System.Runtime.InteropServices;

namespace TiaMcpServer.Contracts.Paths;

/// <summary>
/// The only API for engineering paths: paths from the MCP caller, startup options or TIA Portal,
/// which always denote Windows locations (projects, libraries, archives, VCI workspaces, export
/// targets, TIA install roots, bundle member names). Local runtime paths (temp and staging
/// directories, audit directory, worker locator, installer) keep <see cref="Path"/>.
/// <para>
/// On Windows every member calls <see cref="Path"/>, so production behaviour is the BCL's.
/// The one exception is <see cref="IsPathFullyQualified"/>: netstandard2.0 has no BCL member,
/// so it uses the BCL rule as ported in <see cref="WindowsPathEmulation"/>.
/// </para>
/// <para>
/// Off Windows (development and CI only) a native path starting with a single <c>/</c> uses
/// <see cref="Path"/>, so tests can still do real file I/O under the temp directory; every other
/// path uses <see cref="WindowsPathEmulation"/>, so <c>C:\Projects\A.ap21</c> means what it means
/// on Windows. <c>WindowsPathParityTests</c> guards the emulation against the BCL on Windows.
/// </para>
/// </summary>
public static class WindowsPath
{
    private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <summary>True only off Windows, for a path starting with one <c>/</c> (not a <c>//</c> UNC).</summary>
    public static bool IsNativeUnixPath(string? path) =>
        !IsWindows
        && path is { Length: > 0 }
        && path[0] == '/'
        && !(path.Length > 1 && path[1] == '/');

    private static bool UseBcl(string? path) => IsWindows || IsNativeUnixPath(path);

    public static bool IsPathFullyQualified(string path) =>
        IsNativeUnixPath(path)
            ? Path.IsPathRooted(path)
            : WindowsPathEmulation.IsPathFullyQualified(path);

    public static bool IsPathRooted(string? path) =>
        UseBcl(path) ? Path.IsPathRooted(path) : WindowsPathEmulation.IsPathRooted(path);

    /// <summary>
    /// Off Windows a plain relative path (no drive, no leading separator) resolves against the
    /// native working directory, as Windows resolves it against its own; drive-relative
    /// (<c>C:x</c>) and rooted-without-drive (<c>\x</c>) paths throw <see cref="ArgumentException"/>.
    /// </summary>
    public static string GetFullPath(string path)
    {
        if (UseBcl(path))
            return Path.GetFullPath(path);
        if (path is not null && !WindowsPathEmulation.IsPathRooted(path) && path.IndexOf('\0') < 0)
        {
            return Path.GetFullPath(path.Replace('\\', '/'));
        }

        return WindowsPathEmulation.GetFullPath(path!);
    }

    public static string? GetPathRoot(string? path) =>
        UseBcl(path) ? Path.GetPathRoot(path) : WindowsPathEmulation.GetPathRoot(path);

    public static string? GetDirectoryName(string? path) =>
        UseBcl(path) ? Path.GetDirectoryName(path) : WindowsPathEmulation.GetDirectoryName(path);

    public static string? GetFileName(string? path) =>
        UseBcl(path) ? Path.GetFileName(path) : WindowsPathEmulation.GetFileName(path);

    public static string? GetFileNameWithoutExtension(string? path) =>
        UseBcl(path)
            ? Path.GetFileNameWithoutExtension(path)
            : WindowsPathEmulation.GetFileNameWithoutExtension(path);

    public static string? GetExtension(string? path) =>
        UseBcl(path) ? Path.GetExtension(path) : WindowsPathEmulation.GetExtension(path);

    /// <summary>
    /// Off Windows, a relative engineering part appended to a native root keeps its meaning:
    /// its <c>\</c> separators become <c>/</c>.
    /// </summary>
    public static string Combine(string path1, string path2)
    {
        if (IsWindows || IsNativeUnixPath(path2))
            return Path.Combine(path1, path2);
        if (IsNativeUnixPath(path1))
            return Path.Combine(path1, path2?.Replace('\\', '/')!);
        return WindowsPathEmulation.Combine(path1, path2!);
    }

    public static char[] GetInvalidFileNameChars() =>
        IsWindows ? Path.GetInvalidFileNameChars() : WindowsPathEmulation.GetInvalidFileNameChars();

    public static char[] GetInvalidPathChars() =>
        IsWindows ? Path.GetInvalidPathChars() : WindowsPathEmulation.GetInvalidPathChars();

    /// <summary>
    /// The full path of a <see cref="FileInfo"/>/<see cref="DirectoryInfo"/> handed out by Openness
    /// (project, library, VCI workspace and mapping locations). On Windows this is exactly
    /// <see cref="FileSystemInfo.FullName"/>. Off Windows <c>FullName</c> would prefix the working
    /// directory to a Windows path, so the original path (<see cref="FileSystemInfo.ToString"/>)
    /// goes through <see cref="GetFullPath"/> instead.
    /// </summary>
    public static string? FullNameOf(FileSystemInfo? info)
    {
        if (info is null)
            return null;
        if (IsWindows)
            return info.FullName;
        var original = info.ToString();
        return string.IsNullOrEmpty(original) || IsNativeUnixPath(original)
            ? info.FullName
            : GetFullPath(original);
    }

    /// <summary>
    /// <see cref="FullNameOf"/> for a location that must exist: a null <paramref name="info"/>
    /// throws <see cref="NullReferenceException"/> exactly as the <c>info.FullName</c> read it
    /// replaces, so callers keep their failure behaviour on Windows.
    /// </summary>
    public static string RequiredFullNameOf(FileSystemInfo info)
    {
        var fullName = info.FullName;
        return IsWindows ? fullName : FullNameOf(info)!;
    }

    /// <summary>The separator to append to <paramref name="path"/>: <c>/</c> for a native Unix path, else <c>\</c>.</summary>
    public static char SeparatorFor(string path) => IsNativeUnixPath(path) ? '/' : '\\';

    public static string TrimEndingSeparators(string path) => path.TrimEnd('\\', '/');

    /// <summary>Same location: full paths compared case-insensitively, trailing separators ignored.</summary>
    public static bool PathsEqual(string left, string right) =>
        string.Equals(
            TrimEndingSeparators(GetFullPath(left)),
            TrimEndingSeparators(GetFullPath(right)),
            StringComparison.OrdinalIgnoreCase
        );
}
