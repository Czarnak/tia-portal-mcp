using Siemens.Engineering;
using Siemens.Engineering.HW;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Network;

/// <summary>
/// Production implementation of the Phase 4 subnet lifecycle operations (<c>create_subnet</c>,
/// <c>update_subnet</c>, <c>delete_subnet</c>). Each entry point opens exactly one Openness
/// transaction and performs every requested mutation inside it.
/// </summary>
internal static class SubnetLifecycleService
{
    public static SubnetLifecycleResultInfo Create(
        TiaPortal tiaPortal,
        ProjectBase project,
        string name,
        string networkType,
        int? highestAddress,
        string? transmissionSpeed
    )
    {
        var typeIdentifier = ResolveTypeIdentifier(networkType);

        string? createdSubnetId;
        using (
            var exclusiveAccess = tiaPortal.ExclusiveAccess(
                "Network Phase 4 subnet lifecycle: create_subnet"
            )
        )
        using (var transaction = exclusiveAccess.Transaction(project, "create_subnet"))
        {
            var subnets = project.Subnets;
            NetworkWriteExecutionScope.MarkPossible();
            var subnet = subnets.Create(typeIdentifier, name);
            createdSubnetId = NetworkSubnetSelection.ReadId(subnet);
            NetworkWriteExecutionScope.SetSubnet(createdSubnetId);
            ApplyProfibusAttributes(subnet, highestAddress, transmissionSpeed);
            if (string.IsNullOrWhiteSpace(createdSubnetId))
            {
                createdSubnetId = NetworkSubnetSelection.ReadId(subnet);
                NetworkWriteExecutionScope.SetSubnet(createdSubnetId);
            }
            transaction.CommitOnDispose();
        }

        if (string.IsNullOrWhiteSpace(createdSubnetId))
            throw PostconditionFailed(
                "create_subnet",
                "The create committed but its identity was unreadable. Inspect the project before retrying."
            );
        var result = new SubnetLifecycleResultInfo { SubnetId = createdSubnetId!, Name = name };
        return result;
    }

    public static SubnetLifecycleResultInfo Update(
        TiaPortal tiaPortal,
        ProjectBase project,
        string subnetId,
        string? name,
        int? highestAddress,
        string? transmissionSpeed
    )
    {
        var prepared = ResolveSupportedSubnet(project, subnetId);
        string capturedName;

        using (
            var exclusiveAccess = tiaPortal.ExclusiveAccess(
                "Network Phase 4 subnet lifecycle: update_subnet"
            )
        )
        using (var transaction = exclusiveAccess.Transaction(project, "update_subnet"))
        {
            var subnet = RecheckSubnet(project, subnetId, "update_subnet", prepared);
            NetworkWriteExecutionScope.SetSubnet(subnetId);
            if (name is not null)
            {
                NetworkWriteExecutionScope.MarkPossible();
                subnet.Name = name;
            }

            ApplyProfibusAttributes(subnet, highestAddress, transmissionSpeed);
            capturedName = ReadRequiredSubnetNameOrThrow(subnet, subnetId);
            // Portal can silently ignore a colliding rename.
            if (name is not null && !string.Equals(capturedName, name, StringComparison.Ordinal))
            {
                throw PostconditionFailed(
                    "update_subnet",
                    $"Portal did not rename subnet '{subnetId}' to '{name}'; the subnet is still named '{capturedName}'. "
                        + "Another subnet may already hold that name. No transaction was committed."
                );
            }
            transaction.CommitOnDispose();
        }

        var result = new SubnetLifecycleResultInfo { SubnetId = subnetId, Name = capturedName };
        return result;
    }

    public static SubnetLifecycleResultInfo Delete(
        TiaPortal tiaPortal,
        ProjectBase project,
        string subnetId
    )
    {
        var prepared = ResolveSupportedSubnet(project, subnetId);
        string capturedName;

        using (
            var exclusiveAccess = tiaPortal.ExclusiveAccess(
                "Network Phase 4 subnet lifecycle: delete_subnet"
            )
        )
        using (var transaction = exclusiveAccess.Transaction(project, "delete_subnet"))
        {
            var subnet = RecheckSubnet(project, subnetId, "delete_subnet", prepared);
            capturedName = ReadRequiredSubnetNameOrThrow(subnet, subnetId);
            NetworkWriteExecutionScope.SetSubnet(subnetId);
            NetworkWriteExecutionScope.MarkPossible();
            subnet.Delete();
            transaction.CommitOnDispose();
        }

        var result = new SubnetLifecycleResultInfo { SubnetId = subnetId, Name = capturedName };
        return result;
    }

    /// <summary>
    /// Sets HighestAddress through <see cref="IEngineeringObject.SetAttribute"/>. TransmissionSpeed
    /// is never bound to a guessed Siemens enum type: the current attribute value is read first, and
    /// the requested symbol is parsed case-sensitively against that value's own CLR type.
    /// </summary>
    private static void ApplyProfibusAttributes(
        Subnet subnet,
        int? highestAddress,
        string? transmissionSpeed
    )
    {
        var engineeringObject = (IEngineeringObject)subnet;

        if (highestAddress is not null)
        {
            NetworkWriteExecutionScope.MarkPossible();
            engineeringObject.SetAttribute("HighestAddress", highestAddress.Value);
        }

        if (transmissionSpeed is not null)
        {
            var currentValue =
                engineeringObject.GetAttribute("TransmissionSpeed")
                ?? throw new WorkerOperationException(
                    WorkerFailureCategories.WorkerOperationFailed,
                    "TransmissionSpeed returned null; its enum type could not be determined."
                );
            var requestedValue = Enum.Parse(
                currentValue.GetType(),
                transmissionSpeed,
                ignoreCase: false
            );
            NetworkWriteExecutionScope.MarkPossible();
            engineeringObject.SetAttribute("TransmissionSpeed", requestedValue);
        }
    }

    private static string ResolveTypeIdentifier(string networkType)
    {
        return SubnetLifecycleContract.TypeIdentifierFor(networkType)
            ?? throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"NetworkType '{networkType}' is not supported. Valid values: "
                    + $"{SubnetLifecycleContract.Ethernet}, {SubnetLifecycleContract.Profibus}."
            );
    }

    private static string ReadRequiredSubnetNameOrThrow(Subnet subnet, string subnetId)
    {
        string? name;
        try
        {
            name = subnet.Name;
        }
        catch (EngineeringException exception)
        {
            // Preserve the name postcondition while still letting the worker classify current-execution Portal loss.
            throw new WorkerOperationException(
                WorkerFailureCategories.PostconditionFailed,
                $"subnet lifecycle: Subnet '{subnetId}' did not expose a nonblank Name. No transaction was committed.",
                engineeringError: WorkerExecution.Describe(exception)
            );
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw PostconditionFailed(
                "subnet lifecycle",
                $"Subnet '{subnetId}' did not expose a nonblank Name. No transaction was committed."
            );
        }

        return name!;
    }

    private static (Subnet Subnet, string NetworkType) ResolveSupportedSubnet(
        ProjectBase project,
        string subnetId
    )
    {
        var subnet = NetworkSubnetSelection.Resolve(project, subnetId);
        string? networkType;
        try
        {
            networkType = subnet.NetType.ToString();
        }
        catch (EngineeringException exception)
            when (OpennessExceptions.IsRecoverablePropertyFailure(exception))
        {
            networkType = null;
        }

        if (!SubnetLifecycleContract.IsSupportedNetworkType(networkType))
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetKindUnsupported,
                $"Subnet '{subnetId}' reports a missing or unsupported network type."
            );

        return (subnet, networkType!);
    }

    private static Subnet RecheckSubnet(
        ProjectBase project,
        string subnetId,
        string operationName,
        (Subnet Subnet, string NetworkType) prepared
    )
    {
        (Subnet Subnet, string NetworkType) current;
        try
        {
            current = ResolveSupportedSubnet(project, subnetId);
        }
        catch (WorkerOperationException exception)
        {
            throw PostconditionFailed(
                operationName,
                $"Subnet '{subnetId}' changed before mutation: {exception.Message}"
            );
        }

        if (
            !object.Equals(prepared.Subnet, current.Subnet)
            || !string.Equals(prepared.NetworkType, current.NetworkType, StringComparison.Ordinal)
        )
            throw PostconditionFailed(
                operationName,
                $"Subnet '{subnetId}' changed before mutation. No transaction was committed."
            );

        return current.Subnet;
    }

    private static WorkerOperationException PostconditionFailed(
        string operationName,
        string message
    ) => new(WorkerFailureCategories.PostconditionFailed, $"{operationName}: {message}");
}
