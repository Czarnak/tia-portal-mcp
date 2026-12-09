using System.Globalization;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Network;

/// <summary>Resolves the complete node selector and all requested subnet/IO dependencies before
/// the first scalar setter. Bare signatures forward to the same exact owner/node resolver.
/// Rejected attempts retain the sparse applied settings for recovery.</summary>
public static class NetworkDeviceConfigurator
{
    public static ConfigureNetworkDeviceResultInfo Configure(
        ProjectBase project,
        string deviceName,
        string nodeId,
        string? ipAddress,
        string? subnetMask,
        string? pnDeviceName,
        string? subnetId,
        string? ioSystemSubnetId,
        int? ioSystemNumber
    ) =>
        Configure(
            project,
            new NetworkObjectSelectorInfo
            {
                Kind = NetworkObjectKinds.Node,
                DeviceName = deviceName,
                NodeId = nodeId,
            },
            ipAddress,
            subnetMask,
            pnDeviceName,
            null,
            subnetId,
            ioSystemSubnetId,
            ioSystemNumber
        );

    public static ConfigureNetworkDeviceResultInfo Configure(
        ProjectBase project,
        NetworkObjectSelectorInfo target,
        string? ipAddress,
        string? subnetMask,
        string? pnDeviceName,
        bool? pnDeviceNameAutoGeneration,
        string? subnetId,
        string? ioSystemSubnetId,
        int? ioSystemNumber
    )
    {
        var deviceName = target.DeviceName!;
        var result = new ConfigureNetworkDeviceResultInfo { DeviceName = deviceName };
        var prepared = ResolveConfiguration(
            project,
            target,
            subnetId,
            ioSystemSubnetId,
            ioSystemNumber
        );
        var current = RecheckConfiguration(
            project,
            target,
            subnetId,
            ioSystemSubnetId,
            ioSystemNumber,
            prepared
        );
        var node = (Node)current.Node.Value;
        NetworkWriteExecutionScope.SetNode(current.Node.Target);

        ApplyNodeAttribute(node, NetworkSettingKeys.Address, ipAddress, result);
        ApplyNodeAttribute(node, NetworkSettingKeys.SubnetMask, subnetMask, result);
        // An explicit name is only settable once automatic generation is off; the caller opts in.
        if (pnDeviceNameAutoGeneration is { } generated)
            ApplyNodeAttribute(
                node,
                NetworkSettingKeys.PnDeviceNameAutoGeneration,
                generated,
                generated ? "true" : "false",
                result
            );
        ApplyNodeAttribute(node, NetworkSettingKeys.PnDeviceName, pnDeviceName, result);

        if (!string.IsNullOrWhiteSpace(subnetId))
            ConnectSubnet(node, subnetId!, current.Subnet!, result);

        if (ioSystemNumber.HasValue)
            ConnectIoSystem(current.IoConnector!, current.IoSystem!, ioSystemNumber.Value, result);

        if (result.AppliedSettings.Count == 0)
            result.Messages.Add("No network settings were provided.");

        return result;
    }

    private static ConfigurationSelection ResolveConfiguration(
        ProjectBase project,
        NetworkObjectSelectorInfo target,
        string? subnetId,
        string? ioSystemSubnetId,
        int? ioSystemNumber
    )
    {
        var selection = NetworkObjectSelectorResolver.ResolveNode(project, target);
        if (!selection.Success)
            throw new WorkerOperationException(selection.FailureCategory!, selection.Error!);
        var resolved = selection.Resolved!;
        var subnet = string.IsNullOrWhiteSpace(subnetId)
            ? null
            : NetworkSubnetSelection.Resolve(project, subnetId!);
        if (ioSystemNumber is not { } number)
            return new ConfigurationSelection(resolved, subnet, null, null);

        subnet ??= NetworkSubnetSelection.Resolve(
            project,
            RequireIoSystemSubnetId(ioSystemSubnetId, target.DeviceName!)
        );
        var ioSystem = FindExactlyOneIoSystem(subnet, number);
        var ioConnector = resolved
            .OwningInterface!.IoConnectors.Cast<IoConnector>()
            .FirstOrDefault();
        if (ioConnector is null)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"Device '{target.DeviceName}': the selected network interface exposes no IO connector, so ioSystem cannot be attached. No configuration was attempted."
            );
        }

        return new ConfigurationSelection(resolved, subnet, ioSystem, ioConnector);
    }

    private static ConfigurationSelection RecheckConfiguration(
        ProjectBase project,
        NetworkObjectSelectorInfo target,
        string? subnetId,
        string? ioSystemSubnetId,
        int? ioSystemNumber,
        ConfigurationSelection prepared
    )
    {
        ConfigurationSelection current;
        try
        {
            // Reapply the original selector (including bare uniqueness or legacy index constraints),
            // then compare its resolved owner path and native handles with the prepared selection.
            current = ResolveConfiguration(
                project,
                target,
                subnetId,
                ioSystemSubnetId,
                ioSystemNumber
            );
        }
        catch (WorkerOperationException exception)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.PostconditionFailed,
                $"Network configuration target changed before the first setting: {exception.Message}"
            );
        }

        if (
            !NetworkConfigurationTargetBinding.MatchesObservedNode(
                prepared.Node.Target,
                current.Node.Target
            )
            || !object.Equals(prepared.Node.Value, current.Node.Value)
            || !object.Equals(prepared.Node.OwningInterface, current.Node.OwningInterface)
            || !object.Equals(prepared.Subnet, current.Subnet)
            || !object.Equals(prepared.IoSystem, current.IoSystem)
            || !object.Equals(prepared.IoConnector, current.IoConnector)
        )
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.PostconditionFailed,
                "The node, its interface owner, or a connection target changed before the first setting. No configuration was attempted."
            );
        }

        return current;
    }

    private sealed class ConfigurationSelection
    {
        public ConfigurationSelection(
            ResolvedNetworkObject node,
            Subnet? subnet,
            IoSystem? ioSystem,
            IoConnector? ioConnector
        )
        {
            Node = node;
            Subnet = subnet;
            IoSystem = ioSystem;
            IoConnector = ioConnector;
        }

        public ResolvedNetworkObject Node { get; }
        public Subnet? Subnet { get; }
        public IoSystem? IoSystem { get; }
        public IoConnector? IoConnector { get; }
    }

    private static string RequireIoSystemSubnetId(string? ioSystemSubnetId, string deviceName)
    {
        if (string.IsNullOrWhiteSpace(ioSystemSubnetId))
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.WorkerOperationFailed,
                $"Device '{deviceName}': an IO-system number was requested without an IO-system subnetId, "
                    + "and no subnet was connected in this same call."
            );
        }

        return ioSystemSubnetId!;
    }

    private static void ApplyNodeAttribute(
        Node node,
        string attributeName,
        string? value,
        ConfigureNetworkDeviceResultInfo result
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        ApplyNodeAttribute(node, attributeName, value!, value!, result);
    }

    private static void ApplyNodeAttribute(
        Node node,
        string attributeName,
        object value,
        string reported,
        ConfigureNetworkDeviceResultInfo result
    )
    {
        try
        {
            NetworkWriteExecutionScope.MarkPossible();
            ((IEngineeringObject)node).SetAttribute(attributeName, value);
            result.AppliedSettings[attributeName] = reported;
        }
        catch (EngineeringException ex)
        {
            var category = WorkerExecution.Classify(ex, true);
            throw new WorkerOperationException(
                category,
                WorkerExecution.FailureMessage(ex, category),
                engineeringError: WorkerExecution.Describe(ex),
                configureNetworkDeviceOutcome: result
            );
        }
    }

    /// <summary>Performs the connect action against an already-resolved subnet.</summary>
    private static void ConnectSubnet(
        Node node,
        string subnetId,
        Subnet subnet,
        ConfigureNetworkDeviceResultInfo result
    )
    {
        try
        {
            NetworkWriteExecutionScope.MarkPossible();
            node.ConnectToSubnet(subnet);
            result.AppliedSettings[NetworkSettingKeys.Subnet] = subnetId;
        }
        catch (EngineeringException ex)
        {
            var category = WorkerExecution.Classify(ex, true);
            throw new WorkerOperationException(
                category,
                WorkerExecution.FailureMessage(ex, category),
                engineeringError: WorkerExecution.Describe(ex),
                configureNetworkDeviceOutcome: result
            );
        }
    }

    private static void ConnectIoSystem(
        IoConnector ioConnector,
        IoSystem ioSystem,
        int ioSystemNumber,
        ConfigureNetworkDeviceResultInfo result
    )
    {
        try
        {
            NetworkWriteExecutionScope.MarkPossible();
            ioConnector.ConnectToIoSystem(ioSystem);
            result.AppliedSettings[NetworkSettingKeys.IoSystem] = ioSystemNumber.ToString(
                CultureInfo.InvariantCulture
            );
        }
        catch (EngineeringException ex)
        {
            var category = WorkerExecution.Classify(ex, true);
            throw new WorkerOperationException(
                category,
                WorkerExecution.FailureMessage(ex, category),
                engineeringError: WorkerExecution.Describe(ex),
                configureNetworkDeviceOutcome: result
            );
        }
    }

    /// <summary>
    /// Matches exactly one IO system by its modeled number within the already-resolved owning
    /// subnet. Zero or multiple matches fail closed.
    /// </summary>
    private static IoSystem FindExactlyOneIoSystem(Subnet subnet, int number)
    {
        IoSystem? match = null;
        var count = 0;
        var unreadable = false;
        foreach (IoSystem candidate in subnet.IoSystems)
        {
            var candidateNumber = ReadIoSystemNumber(candidate);
            if (candidateNumber is null || candidateNumber < 0)
                unreadable = true;
            if (candidateNumber != number)
            {
                continue;
            }

            count++;
            if (count == 1)
            {
                match = candidate;
            }
        }

        var failure = NetworkPostconditionChecks.ClassifySelection(count, !unreadable);
        if (failure is null)
        {
            return match!;
        }

        throw new WorkerOperationException(
            failure,
            unreadable
                    ? "IO system identity discovery was unreadable. No configuration was attempted."
                : count > 1
                    ? $"Multiple IO systems report number {number} on the selected subnet; number must select exactly one IO system."
                : $"No IO system with number {number} was found on the selected subnet."
        );
    }

    private static int? ReadIoSystemNumber(IoSystem ioSystem)
    {
        try
        {
            return ioSystem.Number;
        }
        catch (EngineeringException exception)
            when (OpennessExceptions.IsRecoverablePropertyFailure(exception))
        {
            return null;
        }
    }
}
