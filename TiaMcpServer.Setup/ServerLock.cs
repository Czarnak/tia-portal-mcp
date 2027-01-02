namespace TiaMcpServer.Setup;

/// <summary>
/// Keeps the server from starting while its files are replaced. An update ends every program in the
/// folder, and that could stop a change in TIA Portal halfway.
/// </summary>
/// <remarks>
/// Windows does not open the file of a running program for writing, and does not start a program
/// while its file is open for writing. So one attempt answers whether the server runs, and success
/// also keeps an AI app from starting it until this object is disposed or this program ends. Others
/// may read the files: a virus scanner does that for a moment, and it is no reason to wait.
/// </remarks>
internal sealed class ServerLock : IDisposable
{
    private static readonly string[] ProgramPaths =
    [
        ServerProgram.FileName,
        Path.Combine("openness-worker", "TiaMcpServer.OpennessWorker.exe"),
    ];

    private readonly List<FileStream> _files = [];

    private ServerLock() { }

    /// <summary>Returns null while the server or its worker runs from this folder.</summary>
    public static ServerLock? TryTake(string folder)
    {
        var taken = new ServerLock();
        try
        {
            foreach (
                var path in ProgramPaths
                    .Select(path => Path.Combine(folder, path))
                    .Where(File.Exists)
            )
            {
                taken._files.Add(
                    new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)
                );
            }

            return taken;
        }
        catch (IOException)
        {
            taken.Dispose();
            return null;
        }
    }

    public void Dispose() => _files.ForEach(file => file.Dispose());
}
