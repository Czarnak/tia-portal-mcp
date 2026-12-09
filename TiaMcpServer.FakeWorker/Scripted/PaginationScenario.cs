using System.Text.Json.Nodes;

namespace TiaMcpServer.FakeWorker.Scripted;

/// <summary>
/// Network-object pagination worker. <c>responses.json</c> holds envelopes returned in order to
/// every non-hello request, each appended to <c>requests.jsonl</c>. With a <c>block</c> file
/// present, <c>list_network_objects</c> creates <c>entered</c> and waits for <c>release</c>.
/// A response whose <c>error</c> is <c>"crash"</c> exits 3; <c>"timeout"</c> waits for
/// <c>release</c> before answering; an exhausted list exits 2; any exception is written to
/// <c>errors.log</c> and exits 7.
/// </summary>
internal static class PaginationScenario
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(10);

    public static int Run(ScriptedContext context)
    {
        try
        {
            var responses = JsonNode.Parse(context.Read("responses.json"))!.AsArray();
            var next = 0;
            string? line;
            while ((line = context.ReadLine()) is not null)
            {
                var method = ScriptedContext.MethodOf(line);
                if (method == "hello")
                {
                    context.WriteLine(ScriptedContext.Hello());
                    continue;
                }

                context.Append("requests.jsonl", line);
                if (method == "list_network_objects" && context.Exists("block"))
                {
                    File.WriteAllText(context.PathOf("entered"), "1");
                    WaitForRelease(context);
                }

                if (next >= responses.Count)
                    return 2;
                var response = responses[next++]!;
                var error =
                    response["error"] is JsonValue value && value.TryGetValue<string>(out var text)
                        ? text
                        : null;
                if (error == "crash")
                    return 3;
                if (error == "timeout")
                    WaitForRelease(context);
                context.WriteLine(response.ToJsonString());
            }

            return 0;
        }
        catch (Exception exception)
        {
            context.Append("errors.log", exception.ToString());
            return 7;
        }
    }

    private static void WaitForRelease(ScriptedContext context)
    {
        while (!context.Exists("release"))
            Thread.Sleep(PollInterval);
    }
}
