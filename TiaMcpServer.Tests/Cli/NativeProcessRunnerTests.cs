using System.Text;
using TiaMcpServer.Cli.Install;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Cli;

public sealed class NativeProcessRunnerTests
{
    // The clients write UTF-8, while Windows decodes a pipe with a legacy code page by default.
    // "Łukasz" in the path of a registered server would then not match the real path.
    [Fact]
    public void BuildStartInfo_ReadsTheAnswerAsUtf8()
    {
        var startInfo = NativeProcessRunner.BuildStartInfo(new("codex", ["mcp"], false));

        Assert.Equal(Encoding.UTF8, startInfo.StandardOutputEncoding);
        Assert.Equal(Encoding.UTF8, startInfo.StandardErrorEncoding);
    }

    [Fact]
    public void BuildStartInfo_CommandScript_PutsTheWholeCommandInQuotes()
    {
        var startInfo = NativeProcessRunner.BuildStartInfo(
            new(
                "codex",
                ["mcp", "add", "--", @"C:\R&D\a.exe"],
                false,
                @"C:\Users\Jan Kowalski\codex.cmd",
                ExecutableKind.CommandScript
            )
        );

        Assert.Equal(
            """/d /s /c ""C:\Users\Jan Kowalski\codex.cmd" mcp add -- "C:\R&D\a.exe"" """.TrimEnd(),
            startInfo.Arguments
        );
    }

    // npm installs codex.cmd and claude.cmd below the user folder, so a space in the Windows user
    // name reaches cmd.exe, which has its own rules for quotes.
    [WindowsTheory("Windows-only: cmd.exe runs the script.")]
    [InlineData("Jan Kowalski", @"C:\Program Files\tia mcp\TiaMcpServer.exe")]
    [InlineData("Jan", @"C:\Program Files\tia mcp\TiaMcpServer.exe")]
    [InlineData("Jan Kowalski", @"C:\Tools\TiaMcpServer.exe")]
    [InlineData("R&D (Jan)", @"C:\R&D\TiaMcpServer.exe")]
    public async Task RunAsync_CommandScript_ReceivesEveryArgument(string folder, string serverPath)
    {
        var root = Directory.CreateTempSubdirectory("tia-mcp-script-").FullName;
        try
        {
            var script = Path.Combine(
                Directory.CreateDirectory(Path.Combine(root, folder)).FullName,
                "client.cmd"
            );
            File.WriteAllText(script, "@echo off\r\necho [%~1] [%~2] [%~3]\r\n");

            var result = await new NativeProcessRunner().RunAsync(
                new(
                    "client",
                    ["add", serverPath, "--"],
                    false,
                    script,
                    ExecutableKind.CommandScript
                ),
                CancellationToken.None
            );

            Assert.Equal($"[add] [{serverPath}] [--]", result.Stdout.Trim());
            Assert.Equal(0, result.ExitCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
