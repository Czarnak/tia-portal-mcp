using System.Text.Json.Nodes;

namespace TiaMcpServer.FakeWorker.Scripted;

/// <summary>Scripted workers that answer from fixed or sequenced replies.</summary>
internal static class StatusScenarios
{
    /// <summary>
    /// <c>responses.json</c> holds an array of envelopes returned in order to
    /// <c>get_project_status</c>; any other request (or an exhausted list) gets a protocol error.
    /// Each method is appended to <c>requests.log</c> and each reply to <c>requests.log.responses</c>.
    /// </summary>
    public static int StatusSequence(ScriptedContext context)
    {
        var responses = JsonNode.Parse(context.Read("responses.json"))!.AsArray();
        var next = 0;
        string? line;
        while ((line = context.ReadLine()) is not null)
        {
            var method = ScriptedContext.MethodOf(line);
            context.Append("requests.log", method ?? string.Empty);
            string response;
            if (method == "hello")
            {
                response = ScriptedContext.Hello();
            }
            else if (method == "get_project_status" && next < responses.Count)
            {
                response = responses[next++]!.ToJsonString();
            }
            else
            {
                response = new JsonObject
                {
                    ["success"] = false,
                    ["failureCategory"] = "protocol_error",
                    ["error"] = "Unexpected scripted request.",
                }.ToJsonString();
            }

            context.Append("requests.log.responses", response);
            context.WriteLine(response);
        }

        return 0;
    }

    /// <summary>
    /// Answers the hello with the raw line in <c>hello-response</c>. A correct host stops there;
    /// a regressed host's next request is logged and answered so the test fails promptly.
    /// Both lines go to <c>requests.ndjson</c>.
    /// </summary>
    public static int LegacyHello(ScriptedContext context)
    {
        var hello = context.ReadLine();
        context.Append("requests.ndjson", hello ?? string.Empty);
        context.WriteLine(context.Read("hello-response"));

        var next = context.ReadLine();
        if (next is not null)
        {
            context.Append("requests.ndjson", next);
            context.WriteLine("{\"success\":true,\"payload\":\"unexpected engineering request\"}");
        }

        return 0;
    }

    /// <summary>Logs non-hello methods and answers them with the raw line in <c>response</c>.</summary>
    public static int LifecycleIdentity(ScriptedContext context)
    {
        var response = context.Read("response");
        string? line;
        while ((line = context.ReadLine()) is not null)
        {
            var method = ScriptedContext.MethodOf(line);
            if (method == "hello")
            {
                context.WriteLine(ScriptedContext.Hello());
                continue;
            }
            context.Append("methods.log", method ?? string.Empty);
            context.WriteLine(response);
        }

        return 0;
    }

    /// <summary>
    /// A stateful lifecycle worker for <c>project-path</c>: status probes, saves and verifies are
    /// logged to <c>mutations.log</c> as <c>probe:N</c>, <c>save:N</c>, <c>verify:N</c>, where N is
    /// the save revision; the project reads as modified until the first save.
    /// </summary>
    public static int WriteSafetyLease(ScriptedContext context)
    {
        var projectPath = context.Read("project-path");
        var revision = 0;
        string? line;
        while ((line = context.ReadLine()) is not null)
        {
            var method = ScriptedContext.MethodOf(line);
            if (method == "hello")
            {
                context.WriteLine(ScriptedContext.Hello());
                continue;
            }

            JsonObject response;
            switch (method)
            {
                case "probe_project_status_for_lifecycle":
                    context.Append("mutations.log", "probe:" + revision);
                    response = Envelope(
                        StatusPayload("probe_project_status_for_lifecycle", projectPath, revision),
                        projectPath
                    );
                    break;
                case "save_project":
                    revision++;
                    context.Append("mutations.log", "save:" + revision);
                    response = Envelope(
                        new JsonObject
                        {
                            ["success"] = true,
                            ["operation"] = "save_project",
                            ["projectPath"] = projectPath,
                            ["project"] = Status(projectPath, isModified: false),
                        },
                        projectPath
                    );
                    break;
                case "get_basic_project_status":
                    context.Append("mutations.log", "verify:" + revision);
                    response = Envelope(
                        StatusPayload("get_project_status", projectPath, revision),
                        projectPath
                    );
                    break;
                default:
                    response = new JsonObject
                    {
                        ["success"] = false,
                        ["failureCategory"] = "worker_operation_failed",
                        ["error"] = "unexpected method " + method,
                    };
                    break;
            }

            context.WriteLine(response.ToJsonString());
        }

        return 0;
    }

    private static JsonObject Envelope(JsonObject payload, string projectPath) =>
        new()
        {
            ["success"] = true,
            ["payload"] = payload.ToJsonString(),
            ["resolvedProjectPath"] = projectPath,
            ["sessionIdentity"] = new JsonObject
            {
                ["workerSessionId"] = "stateful-test-worker",
                ["sessionGeneration"] = 1,
                ["portalProcessId"] = 4242,
                ["projectPath"] = projectPath,
            },
        };

    private static JsonObject StatusPayload(string operation, string projectPath, int revision) =>
        new()
        {
            ["success"] = true,
            ["operation"] = operation,
            ["projectPath"] = projectPath,
            ["project"] = Status(projectPath, isModified: revision == 0),
        };

    private static JsonObject Status(string projectPath, bool isModified) =>
        new()
        {
            ["isOpen"] = true,
            ["name"] = "Line",
            ["path"] = projectPath,
            ["version"] = null,
            ["author"] = null,
            ["isModified"] = isModified,
            ["creationTime"] = null,
            ["lastModified"] = null,
            ["lastModifiedBy"] = null,
            ["size"] = null,
            ["metadata"] = null,
        };
}
