namespace TiaMcpServer.Cli.Install;

internal sealed record NativeCommand(
    string Executable,
    IReadOnlyList<string> Arguments,
    string? ResolvedPath = null,
    ExecutableKind Kind = ExecutableKind.Native
);
