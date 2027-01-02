using System.Collections.Concurrent;
using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class OwnConnectionsTests
{
    private const string OwnPath =
        @"C:\Users\jan\AppData\Local\TiaPortalMcp\current\TiaMcpServer.exe";

    private static async Task<string[]> RemoveAndListCommandsAsync(string clientsReply)
    {
        var commands = new ConcurrentBag<string>();
        await OwnConnections.RemoveAsync(OwnPath, arguments =>
        {
            commands.Add(string.Join(" ", arguments));
            return Task.FromResult(
                new ServerAnswer(0, arguments[0] == "clients" ? clientsReply : "", "")
            );
        });
        return [.. commands.Order(StringComparer.Ordinal)];
    }

    private static string Client(
        string id,
        string? serverPath,
        bool found = true,
        string name = "tia-portal",
        string limit = "null"
    ) =>
        $$"""
            {"id":"{{id}}","name":"{{id}}","found":{{(
                found ? "true" : "false"
            )}},"registered":{{(
                serverPath is null ? "false" : "true"
            )}},"serverName":"{{name}}","limit":{{limit}},"serverPath":"{{serverPath?.Replace(
                @"\",
                @"\\"
            )}}"}
            """;

    private static string Reply(params string[] clients) =>
        $$"""{"clients":[{{string.Join(",", clients)}}]}""";

    [Fact]
    public async Task Remove_DisconnectsEveryAppThatStartsThisCopy() =>
        Assert.Equal(
            [
                "clients --json",
                "uninstall codex --name=my-tia --json",
                "uninstall copilot --name=tia-portal --json",
            ],
            await RemoveAndListCommandsAsync(
                Reply(Client("copilot", OwnPath), Client("codex", OwnPath, name: "my-tia"))
            )
        );

    // The .NET tool and an extracted zip stay on the computer, so their connections still work.
    [Fact]
    public async Task Remove_KeepsConnectionsOfOtherCopies() =>
        Assert.Equal(
            ["clients --json"],
            await RemoveAndListCommandsAsync(
                Reply(
                    Client("codex", "tia-mcp"),
                    Client("claude-code", @"C:\Tools\tia-mcp\TiaMcpServer.exe"),
                    Client("opencode", serverPath: null)
                )
            )
        );

    // The command of such an app is missing, or would have to run in the folder of the entry.
    [Fact]
    public async Task Remove_SkipsEntriesThatCannotBeChanged() =>
        Assert.Equal(
            ["clients --json"],
            await RemoveAndListCommandsAsync(
                Reply(
                    Client("codex", OwnPath, found: false),
                    Client("claude-code", OwnPath, limit: "\"one-folder\"")
                )
            )
        );

    [Fact]
    public async Task Remove_WithoutAnAnswer_DoesNothing() =>
        Assert.Equal(["clients --json"], await RemoveAndListCommandsAsync("Unhandled exception"));
}
