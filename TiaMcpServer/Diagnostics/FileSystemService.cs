using System.Diagnostics;
using System.Reflection;
using System.Security;

namespace TiaMcpServer.Diagnostics;

public sealed class FileSystemService : IFileSystemService
{
    public static readonly FileSystemService Instance = new();

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public string? GetFileVersion(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var version =
                !string.IsNullOrWhiteSpace(info.ProductVersion) ? info.ProductVersion
                : !string.IsNullOrWhiteSpace(info.FileVersion) ? info.FileVersion
                : null;
            return version;
        }
        catch (Exception ex)
            when (ex is FileNotFoundException or DirectoryNotFoundException or IOException)
        {
            return null;
        }
    }

    public Version? GetAssemblyVersion(string path)
    {
        try
        {
            return AssemblyName.GetAssemblyName(path).Version;
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or BadImageFormatException
                        or UnauthorizedAccessException
                        or SecurityException
            )
        {
            return null;
        }
    }
}
