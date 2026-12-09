// Offline object-access doubles for the source-linked network selector resolver.
namespace Siemens.Engineering
{
    public abstract partial class ProjectBase
    {
        public HW.SubnetComposition Subnets { get; } = new();
    }
}

namespace Siemens.Engineering.HW
{
    public enum NetType
    {
        Ethernet,
        Profibus,
        Other,
    }

    public sealed class SubnetComposition : Composition<Subnet>
    {
        public Func<string, string, Subnet>? CreateAction { get; set; }

        public Subnet Create(string typeIdentifier, string name) =>
            CreateAction?.Invoke(typeIdentifier, name)
            ?? throw new NotSupportedException("Subnet creation must be configured by the test.");
    }

    public sealed class Subnet : NamedObject
    {
        public Dictionary<string, object> Attributes { get; } = new();
        public object? SubnetId { get; set; } = "subnet-a";
        public Exception? IdentityFailure { get; set; }
        public Action? DeleteAction { get; set; }
        public Exception? SetAttributeFailure { get; set; }
        public NetType NetType { get; set; }
        public string TypeIdentifier { get; set; } = "System:Subnet.Ethernet";
        public Composition<Features.IoSystem> IoSystems { get; } = new();

        public override object GetAttribute(string name) =>
            name == "SubnetId"
                ? IdentityFailure is null
                    ? SubnetId!
                    : throw IdentityFailure
                : Attributes.TryGetValue(name, out var value)
                    ? value
                    : base.GetAttribute(name);

        public override void SetAttribute(string name, object value)
        {
            if (SetAttributeFailure is not null)
                throw SetAttributeFailure;
            Attributes[name] = value;
        }

        public int DeleteCalls { get; private set; }

        public void Delete()
        {
            DeleteCalls++;
            DeleteAction?.Invoke();
        }
    }
}

namespace Siemens.Engineering.HW.Features
{
    public enum InterfaceType
    {
        Ethernet,
    }

    public enum InterfaceOperatingMode
    {
        IoController,
    }

    public enum NodeType
    {
        Ethernet,
    }

    public sealed class NetworkInterface : NamedObject
    {
        public InterfaceType InterfaceType { get; set; }
        public InterfaceOperatingMode InterfaceOperatingMode { get; set; }
        public Composition<Node> Nodes { get; } = new();
        public Composition<IoConnector> IoConnectors { get; } = new();
    }

    public sealed class Node : NamedObject
    {
        private string nodeId = "node-a";
        public Func<string>? ReadNodeId { get; set; }
        public string NodeId
        {
            get => ReadNodeId?.Invoke() ?? nodeId;
            set => nodeId = value;
        }
        public NodeType NodeType { get; set; }
        public Dictionary<string, object> Attributes { get; } = new();
        public Action<string>? BeforeSetAttribute { get; set; }
        public Action<HW.Subnet>? ConnectSubnet { get; set; }

        public override void SetAttribute(string name, object value)
        {
            BeforeSetAttribute?.Invoke(name);
            Attributes[name] = value;
        }

        public void ConnectToSubnet(HW.Subnet subnet) => ConnectSubnet?.Invoke(subnet);
    }

    public sealed class IoConnector : NamedObject
    {
        public IoSystem? ConnectedIoSystem { get; private set; }

        public void ConnectToIoSystem(IoSystem ioSystem) => ConnectedIoSystem = ioSystem;
    }

    public sealed class IoSystem : NamedObject
    {
        private int number;
        public Exception? NumberFailure { get; set; }
        public int Number
        {
            get => NumberFailure is null ? number : throw NumberFailure;
            set => number = value;
        }
    }
}

namespace Siemens.Engineering.HW.CommunicationConnections
{
    public enum ConnectionType
    {
        S7Connection,
    }

    public sealed class CommunicationManagement
    {
        public ConnectionComposition Connections { get; } = new();
    }

    public sealed class ConnectionComposition : Composition<Connection> { }

    public class Connection : NamedObject
    {
        public ConnectionType ConnectionType { get; set; }
        public bool IsValid { get; set; }
        public NamedObject? LocalInterface { get; set; }
        public NamedObject? LocalTarget { get; set; }
        public NamedObject? PartnerInterface { get; set; }
        public NamedObject? PartnerTarget { get; set; }
        public string? LocalSubnetName { get; set; }
        public string? PartnerSubnetName { get; set; }
    }

    public sealed class S7Connection : Connection
    {
        public string? LocalConnectionId { get; set; }
        public string? LocalConnectionName { get; set; }
        public long LocalConnectionResourceId { get; set; }
    }

    public sealed class FdlConnection : Connection
    {
        public string? LocalConnectionId { get; set; }
        public string? LocalConnectionName { get; set; }
    }

    public sealed class IsoConnection : Connection
    {
        public string? LocalConnectionId { get; set; }
        public string? LocalConnectionName { get; set; }
    }

    public sealed class IsoOnTcpConnection : Connection
    {
        public string? LocalConnectionId { get; set; }
        public string? LocalConnectionName { get; set; }
    }

    public sealed class PtpConnection : Connection
    {
        public string? LocalConnectionId { get; set; }
        public string? LocalConnectionName { get; set; }
    }

    public sealed class TcpConnection : Connection
    {
        public string? LocalConnectionId { get; set; }
        public string? LocalConnectionName { get; set; }
    }

    public sealed class UdpConnection : Connection
    {
        public string? LocalConnectionId { get; set; }
        public string? LocalConnectionName { get; set; }
    }

    public sealed class HmiConnection : Connection
    {
        public string? LocalConnectionName { get; set; }
    }
}
