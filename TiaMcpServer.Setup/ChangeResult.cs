namespace TiaMcpServer.Setup;

/// <summary>Says what <c>install</c> or <c>uninstall</c> did to one app.</summary>
internal static class ChangeResult
{
    // The report contains the exit code, because docs/guides/installation.md explains each of them.
    public static ActionResult DescribeConnect(string appName, ServerAnswer answer) =>
        new(
            Describe(appName, "connected", answer),
            $"connect {appName}: exit code {answer.ExitCode}"
        );

    public static ActionResult DescribeDisconnect(string appName, ServerAnswer answer) =>
        new(
            Describe(appName, "disconnected", answer),
            $"disconnect {appName}: exit code {answer.ExitCode}"
        );

    private static string Describe(string appName, string change, ServerAnswer answer)
    {
        var reply = ServerReply.Parse<ChangeReply>(answer.Output);
        if (answer.ExitCode == 0 && reply is { Success: true })
        {
            return $"{appName} is {change}. {reply.NextStep ?? $"Restart {appName}."}";
        }

        var reason = new[] { reply?.Message, reply?.Error, answer.Error }.FirstOrDefault(text =>
            !string.IsNullOrWhiteSpace(text)
        );
        reason ??= $"{ServerProgram.FileName} stopped with exit code {answer.ExitCode}.";
        return $"{appName} was not {change}. {reason.Trim()}";
    }
}
