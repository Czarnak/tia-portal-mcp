namespace TiaMcpServer.Setup;

/// <summary>
/// Disconnects the AI apps before Windows removes this copy of the program. Otherwise they would
/// keep trying to start a program that is gone.
/// </summary>
internal static class OwnConnections
{
    public static async Task RemoveAsync(
        string ownServerPath,
        Func<string[], Task<ServerAnswer>> runServer
    )
    {
        var answer = await runServer(["clients", "--json"]);
        if (ServerReply.Parse<ClientsReply>(answer.Output) is not { } reply)
        {
            return;
        }

        // All at once, because the uninstaller waits only 30 seconds. Each app has its own files.
        await Task.WhenAll(
            AppChoices
                .From(reply, ownServerPath)
                .Where(app => app.CanDisconnect && !app.StartsAnotherCopy)
                .Select(app => runServer(app.DisconnectArguments()))
        );
    }
}
