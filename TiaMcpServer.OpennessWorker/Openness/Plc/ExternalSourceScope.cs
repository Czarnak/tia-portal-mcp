using Siemens.Engineering.SW.ExternalSources;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// Owns the temp file and the PlcExternalSource project node created for one import.
///
/// <para>
/// ExternalSources.CreateFromFile adds a node under an "External source files" folder — a visible,
/// persistent change to the user's project that has nothing to do with what they asked for. Every
/// import path must dispose this scope; <see cref="ProjectNodeRemoved"/> then reports whether the
/// removal actually succeeded, and PlcTypePostconditionVerifier turns a false into a user-facing
/// warning.
/// </para>
/// <para>
/// The scope is handed the external source group to create under rather than a PlcSoftware,
/// because a software unit owns its own PlcExternalSourceSystemGroup: a unit-scoped type must
/// register its source under the unit, not under the top-level PLC.
/// </para>
/// </summary>
internal sealed class ExternalSourceScope : IDisposable
{
    private readonly string _tempDirectory;
    private readonly BlockSourceArtifactTracker? _observer;
    private PlcExternalSource? _source;
    private bool _disposed;

    private ExternalSourceScope(
        string tempDirectory,
        PlcExternalSource source,
        string filePath,
        BlockSourceArtifactTracker? observer
    )
    {
        _tempDirectory = tempDirectory;
        _source = source;
        FilePath = filePath;
        _observer = observer;
    }

    public PlcExternalSource Source =>
        _source ?? throw new ObjectDisposedException(nameof(ExternalSourceScope));

    public string FilePath { get; }

    /// <summary>True once the project node is gone. Read by the postcondition verifier.</summary>
    public bool ProjectNodeRemoved { get; private set; }

    /// <summary>
    /// Writes <paramref name="content"/> to a temp file and registers it under
    /// <paramref name="externalSourceGroup"/> — the group of the software scope that owns the
    /// object being written (the PLC's, or a software unit's own).
    /// </summary>
    public static ExternalSourceScope Create(
        PlcExternalSourceSystemGroup externalSourceGroup,
        string fileName,
        string content,
        BlockSourceArtifactTracker? observer = null
    )
    {
        if (externalSourceGroup is null)
            throw new ArgumentNullException(nameof(externalSourceGroup));
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("A file name is required.", nameof(fileName));

        var tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tia-mcp-source-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var filePath = Path.Combine(tempDirectory, fileName);
            File.WriteAllBytes(filePath, SourceTextEncoding.ForFile(content));

            var sourceName =
                Path.GetFileNameWithoutExtension(fileName)
                + "_tiamcp_"
                + Guid.NewGuid().ToString("N").Substring(0, 8);

            observer?.BeforeCreateFromFile();
            PlcWriteExecutionScope.MarkPossible();
            var source = externalSourceGroup.ExternalSources.CreateFromFile(sourceName, filePath);
            observer?.AfterCreateFromFileReturned();

            return new ExternalSourceScope(tempDirectory, source, filePath, observer);
        }
        catch (Exception exception)
        {
            TryDeleteDirectory(tempDirectory);
            if (observer is not null && PlcWriteExecutionScope.IsRecoverable(exception))
            {
                throw new WorkerOperationException(
                    TiaMcpServer.Contracts.Worker.WorkerFailureCategories.WorkerOperationFailed,
                    BlockImportDiagnosticSanitizer.Failure(
                        BlockImportDiagnosticContext.SourceNodeCreation,
                        exception
                    )
                );
            }
            throw;
        }
    }

    /// <summary>
    /// Runs a target re-check that happens after the temporary source node was registered.
    ///
    /// <para>
    /// The original precondition refusal is retained when the operation-owned node is removed.
    /// Execution evidence still records possible mutation because source registration already ran.
    /// If removal fails, the refusal becomes <c>worker_operation_failed</c> with the cleanup warning,
    /// because the project may now hold a stray node. A later <see cref="Dispose"/> is a no-op.
    /// </para>
    /// </summary>
    public T RecheckAfterRegistration<T>(Func<T> recheck)
    {
        if (recheck is null)
            throw new ArgumentNullException(nameof(recheck));

        try
        {
            return recheck();
        }
        catch (WorkerOperationException refusal)
            when (TiaMcpServer.Contracts.Worker.WorkerFailureCategories.IsPreconditionRefusal(
                    refusal.FailureCategory
                )
            )
        {
            Dispose();
            if (ProjectNodeRemoved)
                throw;

            throw new WorkerOperationException(
                TiaMcpServer.Contracts.Worker.WorkerFailureCategories.WorkerOperationFailed,
                refusal.Message
                    + " The temporary external source registered for this write could not be removed.",
                new[] { BlockImportDiagnosticSanitizer.SourceNodeCleanupWarning() }
            );
        }
    }

    public void Dispose() => Dispose(preservePrimaryPortalLoss: false);

    // Keep best-effort native cleanup while the original Portal-loss failure is unwinding.
    internal void DisposeAfterPortalLoss() => Dispose(preservePrimaryPortalLoss: true);

    private void Dispose(bool preservePrimaryPortalLoss)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _source?.Delete();
            ProjectNodeRemoved = true;
        }
        catch (Exception ex)
            when (preservePrimaryPortalLoss || PlcWriteExecutionScope.IsRecoverable(ex))
        {
            // Surfaced as a worker warning rather than swallowed: a surviving node is a real,
            // user-visible change to their project that they need to know about.
            Console.Error.WriteLine(
                _observer is null
                    ? $"Failed to remove the temporary external source node from the project: {ex.Message}"
                    : BlockImportDiagnosticSanitizer.Failure(
                        BlockImportDiagnosticContext.SourceNodeDeletion,
                        ex
                    )
            );
        }
        finally
        {
            _observer?.AfterDeleteAttempt(ProjectNodeRemoved);
            _source = null;
            TryDeleteDirectory(_tempDirectory);
        }
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception)
        {
            // A leftover temp directory is harmless; a leftover project node is not. Catching
            // everything is deliberate: Dispose runs inside a finally while another exception may
            // already be unwinding, and a cleanup failure here must never replace that exception.
        }
    }
}
