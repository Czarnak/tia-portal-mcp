using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace TiaMcpServer.Setup;

// What TiaMcpServer.exe answers with --json, reduced to the members that the window uses.
// .NET Framework reads JSON with this serializer, so the window needs no extra library file.

[DataContract]
internal sealed class DoctorReply
{
    [DataMember(Name = "hostVersion")]
    public string? HostVersion { get; set; }

    [DataMember(Name = "checks")]
    public List<DoctorCheck>? Checks { get; set; }
}

[DataContract]
internal sealed class DoctorCheck
{
    [DataMember(Name = "id")]
    public string? Id { get; set; }

    [DataMember(Name = "status")]
    public string? Status { get; set; }

    [DataMember(Name = "message")]
    public string? Message { get; set; }

    [DataMember(Name = "remediation")]
    public string? Remediation { get; set; }

    [DataMember(Name = "evidence")]
    public Dictionary<string, string?>? Evidence { get; set; }

    public bool Passed => Status == "passed";

    public bool Failed => Status == "failed";

    public string? FindEvidence(string key) =>
        Evidence is not null && Evidence.TryGetValue(key, out var value) ? value : null;
}

[DataContract]
internal sealed class ClientsReply
{
    [DataMember(Name = "clients")]
    public List<ClientState>? Clients { get; set; }
}

[DataContract]
internal sealed class ClientState
{
    [DataMember(Name = "id")]
    public string Id { get; set; } = "";

    [DataMember(Name = "name")]
    public string Name { get; set; } = "";

    [DataMember(Name = "found")]
    public bool Found { get; set; }

    [DataMember(Name = "registered")]
    public bool? Registered { get; set; }

    [DataMember(Name = "accessMode")]
    public string? AccessMode { get; set; }

    [DataMember(Name = "tiaProject")]
    public string? TiaProject { get; set; }

    [DataMember(Name = "serverPath")]
    public string? ServerPath { get; set; }

    /// <summary>The name of the entry, which the user may have chosen.</summary>
    [DataMember(Name = "serverName")]
    public string? ServerName { get; set; }

    /// <summary>"some-files" or "one-folder" when the entry does not apply everywhere.</summary>
    [DataMember(Name = "limit")]
    public string? Limit { get; set; }

    [DataMember(Name = "error")]
    public string? Error { get; set; }
}

/// <summary>The answer of <c>install</c> and <c>uninstall</c>.</summary>
[DataContract]
internal sealed class ChangeReply
{
    [DataMember(Name = "success")]
    public bool Success { get; set; }

    [DataMember(Name = "message")]
    public string? Message { get; set; }

    [DataMember(Name = "error")]
    public string? Error { get; set; }

    [DataMember(Name = "nextStep")]
    public string? NextStep { get; set; }
}

internal static class ServerReply
{
    /// <summary>Returns null when the text is not the expected JSON, for example after a crash.</summary>
    public static T? Parse<T>(string json)
        where T : class
    {
        var serializer = new DataContractJsonSerializer(
            typeof(T),
            new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true }
        );
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return serializer.ReadObject(stream) as T;
        }
        catch (SerializationException)
        {
            return null;
        }
    }
}
