using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TiaMcpServer.FakeWorker.Scripted;

/// <summary>Scripted workers that answer each request with the content of a root file.</summary>
internal static class PlannerScenarios
{
    /// <summary>
    /// Every request is appended to <c>requests</c>. Replies start from <c>envelope</c> (<c>hello</c>
    /// for the handshake); other methods except <c>get_project_status</c> take their payload from the
    /// <c>payloads</c> object, keyed <c>method|tagName</c>, <c>method|alarmName</c> or
    /// <c>method|offset</c> (offset &gt; 0) and falling back to <c>method</c>. A missing key fails with
    /// <c>target_not_found</c>.
    /// </summary>
    public static int HmiPlanner(ScriptedContext context)
    {
        string? line;
        while ((line = context.ReadLine()) is not null)
        {
            context.Append("requests", line);
            var request = JsonNode.Parse(line)!.AsObject();
            var method = (string?)request["method"];
            JsonObject envelope;
            if (method == "hello")
            {
                envelope = JsonNode.Parse(context.Read("hello"))!.AsObject();
            }
            else
            {
                envelope = JsonNode.Parse(context.Read("envelope"))!.AsObject();
                if (method != "get_project_status")
                {
                    var payloads = JsonNode.Parse(context.Read("payloads"))!.AsObject();
                    var key = method + HmiKeySuffix(request["hmiQuery"] as JsonObject);
                    if (
                        payloads.TryGetPropertyValue(key, out var value)
                        || payloads.TryGetPropertyValue(method!, out value)
                    )
                    {
                        envelope["payload"] = value?.DeepClone();
                    }
                    else
                    {
                        envelope["success"] = false;
                        envelope["failureCategory"] = "target_not_found";
                        envelope["error"] = "No fixture target";
                    }
                }
            }

            context.WriteLine(envelope.ToJsonString());
        }

        return 0;
    }

    /// <summary>PLC inventory and type reference replies use separate files; requests are logged.</summary>
    public static int PlcPlanner(ScriptedContext context) =>
        AnswerFromFiles(
            context,
            logRequests: true,
            (method, _) =>
                method switch
                {
                    "list_tag_tables" => "inventory",
                    "read_cross_references" => "references",
                    _ => "status",
                }
        );

    /// <summary><c>hello</c>, <c>plan</c> for <c>vci_plan</c>, otherwise <c>status</c>; requests logged.</summary>
    public static int VciPlanner(ScriptedContext context) =>
        AnswerFromFiles(
            context,
            logRequests: true,
            (method, _) => method == "vci_plan" ? "plan" : "status"
        );

    /// <summary><c>hello</c>, otherwise <c>response</c>; no request log.</summary>
    public static int VciDomain(ScriptedContext context) =>
        AnswerFromFiles(context, logRequests: false, (_, _) => "response");

    /// <summary>
    /// <c>hello</c>; planning methods answer <c>plan-&lt;operationId&gt;</c> when present, else
    /// <c>plan</c>; everything else <c>status</c>. Requests logged.
    /// </summary>
    public static int LibraryPlanner(ScriptedContext context) =>
        AnswerFromFiles(
            context,
            logRequests: true,
            (method, request) =>
            {
                if (!IsLibraryPlan(method))
                    return "status";
                var specific = "plan-" + OperationId(request);
                return context.Exists(specific) ? specific : "plan";
            }
        );

    /// <summary>
    /// Requests logged. Global plans answer <c>plan-b</c> for operation <c>b</c>, else <c>plan</c>;
    /// global master-copy deletes answer <c>failure</c> for <c>b</c>, else <c>mutation</c>; a
    /// project type create answers <c>type-result</c> and arms release, which otherwise answers
    /// <c>missing-type</c>. A <c>recorded-plan-&lt;id&gt;</c> or <c>recorded-mutation-&lt;id&gt;</c>
    /// file overrides any of these.
    /// </summary>
    public static int LibraryDomain(ScriptedContext context)
    {
        var typeCreated = false;
        return AnswerFromFiles(
            context,
            logRequests: true,
            (method, request) =>
            {
                var operationId = OperationId(request);
                var file = method switch
                {
                    "library_global_plan" => operationId == "b" ? "plan-b" : "plan",
                    "library_global_delete_master_copy" => operationId == "b"
                        ? "failure"
                        : "mutation",
                    _ => "status",
                };
                if (method == "library_project_create_type")
                {
                    typeCreated = true;
                    file = "type-result";
                }

                if (method == "library_project_release_type_version")
                    file = typeCreated ? "type-result" : "missing-type";
                var recorded =
                    (IsLibraryPlan(method) ? "recorded-plan-" : "recorded-mutation-") + operationId;
                return context.Exists(recorded) ? recorded : file;
            }
        );
    }

    /// <summary>
    /// Non-hello methods are appended to <c>requests</c>; <c>get_project_status</c> answers a payload
    /// carrying the request sequence number, everything else the raw <c>response</c>.
    /// </summary>
    public static int TransportLifetime(ScriptedContext context)
    {
        var sequence = 0;
        string? line;
        while ((line = context.ReadLine()) is not null)
        {
            var method = ScriptedContext.MethodOf(line);
            if (method == "hello")
            {
                context.WriteLine(context.Read("hello"));
                continue;
            }

            sequence++;
            context.Append("requests", method ?? string.Empty);
            context.WriteLine(
                method == "get_project_status"
                    ? "{\"success\":true,\"payload\":\""
                        + sequence.ToString(CultureInfo.InvariantCulture)
                        + "\"}"
                    : context.Read("response")
            );
        }

        return 0;
    }

    private static int AnswerFromFiles(
        ScriptedContext context,
        bool logRequests,
        Func<string?, JsonObject, string> fileFor
    )
    {
        string? line;
        while ((line = context.ReadLine()) is not null)
        {
            if (logRequests)
                context.Append("requests", line);
            var request = JsonNode.Parse(line)!.AsObject();
            var method = (string?)request["method"];
            context.WriteLine(context.Read(method == "hello" ? "hello" : fileFor(method, request)));
        }

        return 0;
    }

    private static bool IsLibraryPlan(string? method) =>
        method is "library_global_plan" or "library_project_plan";

    private static string OperationId(JsonObject request) =>
        request["libraryWrite"]?["operationId"]?.GetValue<string>() ?? string.Empty;

    /// <summary>The PowerShell original: first truthy of tagName, alarmName, then offset &gt; 0.</summary>
    private static string HmiKeySuffix(JsonObject? query)
    {
        if (query is null)
            return string.Empty;
        if (Text(query["tagName"]) is { Length: > 0 } tag)
            return "|" + tag;
        if (Text(query["alarmName"]) is { Length: > 0 } alarm)
            return "|" + alarm;
        return
            query["offset"] is JsonValue offset
            && offset.TryGetValue<long>(out var value)
            && value > 0
            ? "|" + value.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String
            ? value.GetValue<string>()
            : null;
}
