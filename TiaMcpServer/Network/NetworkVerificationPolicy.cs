using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;

namespace TiaMcpServer.Network;

internal sealed class NetworkVerificationPolicy(NetworkExecutionLedger ledger)
    : IWriteVerificationPolicy<NetworkOperationRequest>
{
    public string ReadTool => "network_read";

    public bool HasReadBack(NetworkOperationRequest item) => false;

    public Task<WriteOperationVerification> ReadBackAsync(
        NetworkOperationRequest item,
        StructuredOperationFailure? failure
    ) => throw new NotSupportedException();

    public IReadOnlyList<string> ObjectKeys(NetworkOperationRequest item, bool asLater) =>
        ledger.ObjectKeys(item, asLater);

    public bool MayHaveChanged(NetworkOperationRequest item, StructuredOperationItem outcome) =>
        ledger.MayHaveChanged(item.OperationId);
}
