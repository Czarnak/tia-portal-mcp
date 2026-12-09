using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Library;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Vci;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.OpennessWorker.Worker;

/// <summary>
/// Thrown by worker-side validation and Siemens-call-site code to carry a closed failure
/// category (and any warnings gathered before the failure) up to <see cref="Program"/>'s
/// dedicated catch, so the resulting <see cref="WorkerResponse"/> is categorized without
/// <see cref="Program"/> inferring the category from free-text messages. Never thrown with
/// <see cref="WorkerFailureCategories.WorkerTimeout"/> or <see cref="WorkerFailureCategories.WorkerCrashed"/>:
/// those are host-only determinations made by observing the ABSENCE of a worker response, which
/// this exception — thrown BY a responding worker — can never represent.
/// </summary>
public sealed class WorkerOperationException : Exception
{
    /// <summary>One of <see cref="WorkerFailureCategories"/>'s approved values. Set once at construction, never mutated.</summary>
    public string FailureCategory { get; }

    /// <summary>Warnings gathered before the failure. Never null; empty when none were supplied.</summary>
    public IReadOnlyList<string> Warnings { get; }

    public BlockImportOutcomeInfo? BlockImportOutcome { get; }

    public HmiWriteOutcomeInfo? HmiWriteOutcome { get; }

    public VciWriteOutcomeInfo? VciWriteOutcome { get; }

    public LibraryWriteOutcomeInfo? LibraryWriteOutcome { get; }

    /// <summary>The Siemens exception this wraps, so a call site that catches one can forward it instead of flattening it to text.</summary>
    public EngineeringErrorInfo? EngineeringError { get; }

    public ConfigureNetworkDeviceResultInfo? ConfigureNetworkDeviceOutcome { get; }

    public WorkerOperationException(
        string failureCategory,
        string message,
        IReadOnlyList<string>? warnings = null,
        BlockImportOutcomeInfo? blockImportOutcome = null,
        HmiWriteOutcomeInfo? hmiWriteOutcome = null,
        VciWriteOutcomeInfo? vciWriteOutcome = null,
        EngineeringErrorInfo? engineeringError = null,
        ConfigureNetworkDeviceResultInfo? configureNetworkDeviceOutcome = null,
        LibraryWriteOutcomeInfo? libraryWriteOutcome = null
    )
        : base(message)
    {
        if (!WorkerFailureCategories.IsKnown(failureCategory))
        {
            throw new ArgumentException(
                $"'{failureCategory}' is not an approved WorkerFailureCategories value.",
                nameof(failureCategory)
            );
        }

        FailureCategory = failureCategory;
        Warnings = warnings is null
            ? Array.Empty<string>()
            : new List<string>(warnings).AsReadOnly();
        BlockImportOutcome = blockImportOutcome;
        HmiWriteOutcome = hmiWriteOutcome;
        VciWriteOutcome = vciWriteOutcome;
        LibraryWriteOutcome = libraryWriteOutcome;
        EngineeringError = engineeringError;
        ConfigureNetworkDeviceOutcome = configureNetworkDeviceOutcome;
    }
}
