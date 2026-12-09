using Siemens.Engineering;
using Siemens.Engineering.HW;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Network;

/// <summary>Exact SubnetId selection shared by Network writes. Unreadable candidates cannot prove uniqueness.</summary>
internal static class NetworkSubnetSelection
{
    internal static Subnet Resolve(ProjectBase project, string subnetId)
    {
        var matches = new List<Subnet>();
        var complete = true;
        foreach (Subnet candidate in project.Subnets)
        {
            var candidateId = ReadId(candidate);
            if (string.IsNullOrWhiteSpace(candidateId))
                complete = false;
            else if (string.Equals(candidateId, subnetId, StringComparison.Ordinal))
                matches.Add(candidate);
        }

        var failure = NetworkPostconditionChecks.ClassifySelection(matches.Count, complete);
        if (failure is not null)
        {
            throw new WorkerOperationException(
                failure,
                !complete
                        ? "Subnet identity discovery was unreadable. No subnet mutation was attempted."
                    : matches.Count == 0 ? $"No subnet with subnetId '{subnetId}' was found."
                    : $"Multiple subnets report subnetId '{subnetId}'."
            );
        }

        return matches[0];
    }

    internal static string? ReadId(Subnet subnet)
    {
        try
        {
            return ((IEngineeringObject)subnet).GetAttribute("SubnetId") as string;
        }
        catch (EngineeringException exception)
            when (OpennessExceptions.IsRecoverablePropertyFailure(exception))
        {
            return null;
        }
    }
}
