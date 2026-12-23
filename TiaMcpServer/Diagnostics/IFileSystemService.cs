namespace TiaMcpServer.Diagnostics;

public interface IFileSystemService
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    string? GetFileVersion(string path);

    /// <summary>The .NET assembly version, or null when the file is missing or unreadable.</summary>
    Version? GetAssemblyVersion(string path);
}
