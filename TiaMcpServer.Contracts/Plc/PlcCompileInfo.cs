using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Block;

namespace TiaMcpServer.Contracts.Plc;

public class PlcCompileInfo
{
    public string PlcName { get; set; } = string.Empty;

    public string? DeviceName { get; set; }

    public string State { get; set; } = string.Empty;

    public int ErrorCount { get; set; }

    public int WarningCount { get; set; }

    /// <summary>
    /// The sanitized compiler-invocation error when compilation failed before a
    /// <c>CompilerResult</c> was produced; present only on that failure.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EngineeringError { get; set; }

    /// <summary>
    /// Kept <c>Error</c> rows owned by the import target; present only on an import-outcome PLC
    /// whose target was located and whose walk was not truncated.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TargetErrorCount { get; set; }

    /// <summary>
    /// Kept <c>Error</c> rows inside another object node; present under the same condition as
    /// <see cref="TargetErrorCount"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OtherErrorCount { get; set; }

    public List<CompileMessageInfo> Messages { get; set; } = new List<CompileMessageInfo>();

    public List<string> DiagnosticNotes { get; set; } = new List<string>();
}
