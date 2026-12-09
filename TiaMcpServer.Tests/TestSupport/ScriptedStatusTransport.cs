using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Tests.TestSupport;

/// <summary>Deliberately malformed worker replies for host identity validation tests.
/// Replies are fixed independently of requests; this does not change FakeWorker source-state gates.</summary>
internal sealed class ScriptedStatusTransport : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "tia-status-transport-" + Guid.NewGuid().ToString("N")
    );
    private readonly string _requestLog;
    private readonly PersistentWorkerTransport _transport;
    private readonly DiagnosticLogger _logger = new();

    public ScriptedStatusTransport(OpennessWorkerClient client, params WorkerResponse[] responses)
    {
        Directory.CreateDirectory(_directory);
        _requestLog = Path.Combine(_directory, "requests.log");
        File.WriteAllText(
            Path.Combine(_directory, "responses.json"),
            JsonSerializer.Serialize(responses, WorkerJson.Envelope),
            new UTF8Encoding(false)
        );
        _transport = ScriptedWorker.CreateTransport(
            "status-sequence",
            _directory,
            TimeSpan.FromSeconds(15),
            _logger
        );
        typeof(OpennessWorkerClient)
            .GetField("_transport", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(client, _transport);
    }

    public string[] Requests => File.ReadAllLines(_requestLog);
    public string Diagnostics =>
        string.Join(Environment.NewLine, _logger.Lines)
        + (
            File.Exists(_requestLog + ".responses")
                ? File.ReadAllText(_requestLog + ".responses")
                : ""
        );

    public static WorkerResponse Success(string projectPath, params string[] warnings) =>
        new()
        {
            Success = true,
            Payload = "{}",
            ResolvedProjectPath = projectPath,
            SessionIdentity = new WorkerSessionIdentity
            {
                WorkerSessionId = "scripted-status-worker",
                SessionGeneration = 1,
                PortalProcessId = 4242,
                ProjectPath = projectPath,
            },
            Warnings = warnings.ToList(),
        };

    public void Dispose()
    {
        _transport.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private sealed class DiagnosticLogger : ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Lines.Enqueue(formatter(state, exception));
    }
}
