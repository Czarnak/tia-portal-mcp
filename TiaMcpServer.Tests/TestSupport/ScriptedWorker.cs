using Microsoft.Extensions.Logging;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Tests.TestSupport;

/// <summary>
/// Starts a scripted FakeWorker scenario (<c>--scripted name --root dir</c>) behind a real
/// <see cref="PersistentWorkerTransport"/>, so process start, crash, hang and kill behaviour stay
/// covered. Each scenario reads its inputs from, and writes its logs to, files under the root.
/// </summary>
internal static class ScriptedWorker
{
    public static PersistentWorkerTransport CreateTransport(
        string scenario,
        string root,
        TimeSpan timeout,
        ILogger? logger = null
    ) =>
        new(
            FakeWorkerLocator.Locate(),
            timeout,
            logger,
            $"--scripted {scenario} --root \"{root}\""
        );
}
