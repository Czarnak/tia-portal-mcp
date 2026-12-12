using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.FakeWorker.Scripted;

/// <summary>
/// <c>--scripted &lt;name&gt; --root &lt;dir&gt;</c>: a small line-protocol worker for tests that need
/// exact replies, crashes or hangs. Each scenario reads its inputs from, and writes its logs to,
/// files under the root; none reads environment variables. Unknown names exit with 64.
/// </summary>
internal static class ScriptedWorkerHost
{
    public const int UnknownScenarioExitCode = 64;

    private static readonly Dictionary<string, Func<ScriptedContext, int>> Scenarios = new(
        StringComparer.Ordinal
    )
    {
        ["status-sequence"] = StatusScenarios.StatusSequence,
        ["legacy-hello"] = StatusScenarios.LegacyHello,
        ["lifecycle-identity"] = StatusScenarios.LifecycleIdentity,
        ["write-safety-lease"] = StatusScenarios.WriteSafetyLease,
        ["hmi-planner"] = PlannerScenarios.HmiPlanner,
        ["plc-planner"] = PlannerScenarios.PlcPlanner,
        ["vci-planner"] = PlannerScenarios.VciPlanner,
        ["vci-domain"] = PlannerScenarios.VciDomain,
        ["library-planner"] = PlannerScenarios.LibraryPlanner,
        ["library-domain"] = PlannerScenarios.LibraryDomain,
        ["transport-lifetime"] = PlannerScenarios.TransportLifetime,
        ["network-pagination"] = PaginationScenario.Run,
    };

    /// <summary>Null when <paramref name="args"/> do not select a scripted scenario; otherwise its exit code.</summary>
    public static int? TryRun(string[] args)
    {
        var name = Option(args, "--scripted");
        if (name is null)
            return null;
        var root = Option(args, "--root");
        if (root is null || !Scenarios.TryGetValue(name, out var scenario))
        {
            Console.Error.WriteLine(
                root is null ? "--scripted requires --root" : $"unknown scripted scenario '{name}'"
            );
            return UnknownScenarioExitCode;
        }

        return scenario(new ScriptedContext(root));
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}

/// <summary>Line I/O and root-file helpers shared by the scripted scenarios.</summary>
internal sealed class ScriptedContext
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public ScriptedContext(string root) => Root = root;

    public string Root { get; }

    public string PathOf(string name) => Path.Combine(Root, name);

    public bool Exists(string name) => File.Exists(PathOf(name));

    public string Read(string name) => File.ReadAllText(PathOf(name), Utf8);

    public void Append(string name, string line) =>
        File.AppendAllText(PathOf(name), line + Environment.NewLine, Utf8);

    public string? ReadLine() => Console.In.ReadLine();

    public void WriteLine(string line)
    {
        Console.Out.WriteLine(line);
        Console.Out.Flush();
    }

    /// <summary>The current protocol's successful hello reply.</summary>
    public static string Hello() =>
        JsonSerializer.Serialize(
            new
            {
                success = true,
                payload = "{}",
                protocolVersion = WorkerProtocol.Version,
                capabilities = WorkerProtocol.RequiredCapabilities,
            }
        );

    public static string? MethodOf(string requestLine) =>
        JsonNode.Parse(requestLine)?["method"]?.GetValue<string>();
}
