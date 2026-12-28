using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Plc;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class CompileCheckInfoTests
{
    private static readonly JsonSerializerOptions JsonOptions = WorkerJson.ExplicitNullPayload;

    [Fact]
    public void LegacyJsonRetainsUnknownDeviceIdentityAsExplicitNull()
    {
        var plc = JsonSerializer.Deserialize<PlcCompileInfo>(
            "{\"plcName\":\"Legacy_PLC\"}",
            JsonOptions
        )!;

        using var roundTripped = JsonDocument.Parse(JsonSerializer.Serialize(plc, JsonOptions));

        Assert.Equal("Legacy_PLC", plc.PlcName);
        Assert.Null(plc.DeviceName);
        Assert.Equal(
            JsonValueKind.Null,
            roundTripped.RootElement.GetProperty("deviceName").ValueKind
        );
    }

    [Fact]
    public void EngineeringError_NullIsOmittedInJson()
    {
        var plc = new PlcCompileInfo { PlcName = "PLC_1", EngineeringError = null };

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(plc, JsonOptions));

        Assert.False(json.RootElement.TryGetProperty("engineeringError", out _));
    }

    [Fact]
    public void EngineeringError_RoundTrips()
    {
        var plc = new PlcCompileInfo
        {
            PlcName = "PLC_1",
            EngineeringError = "[removed] compilation detail",
        };

        var serialized = JsonSerializer.Serialize(plc, JsonOptions);
        using var json = JsonDocument.Parse(serialized);
        Assert.Equal(
            "[removed] compilation detail",
            json.RootElement.GetProperty("engineeringError").GetString()
        );

        var roundTripped = JsonSerializer.Deserialize<PlcCompileInfo>(serialized, JsonOptions)!;
        Assert.Equal("[removed] compilation detail", roundTripped.EngineeringError);
    }

    [Fact]
    public void CompileCheckReportWritesNoOwnerMembers()
    {
        // Catches: owner/object/owner counts leaking into compile_check documents as nulls.
        var report = new CompileCheckReport { Scope = "plc", OverallState = "Error" };
        report.Plcs.Add(
            new PlcCompileInfo
            {
                PlcName = "PLC_1",
                State = "Error",
                ErrorCount = 1,
                Messages =
                {
                    new CompileMessageInfo
                    {
                        Description = "Expression expected.",
                        Path = "Network 1",
                        Severity = "Error",
                    },
                },
            }
        );

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(report, JsonOptions));

        var plc = json.RootElement.GetProperty("plcs")[0];
        Assert.False(plc.TryGetProperty("targetErrorCount", out _));
        Assert.False(plc.TryGetProperty("otherErrorCount", out _));
        var message = plc.GetProperty("messages")[0];
        Assert.False(message.TryGetProperty("owner", out _));
        Assert.False(message.TryGetProperty("object", out _));
    }
}
