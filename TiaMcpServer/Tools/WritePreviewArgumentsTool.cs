using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Safety.Pipeline;

namespace TiaMcpServer.Tools;

internal interface IWritePreviewInvocation
{
    ValueTask<CallToolResult> InvokeAsync(
        string toolName,
        IReadOnlyDictionary<string, JsonElement> arguments,
        string? previewId,
        Func<
            IDictionary<string, JsonElement>,
            CancellationToken,
            ValueTask<CallToolResult>
        > invokeWrite,
        Func<WriteToolError, CallToolResult> rejectWrite,
        CancellationToken cancellationToken
    );
}

/// <summary>Exposes the reference form while keeping the existing SDK binding and validation for direct inputs.</summary>
internal sealed class WritePreviewArgumentsTool : DelegatingMcpServerTool
{
    private const string PreviewIdKey = "previewId";
    private const string DryRunKey = "dryRun";
    private const string PreviewIdPrefix = "wp1_";
    private const int PreviewIdLength = 47;

    private readonly Tool _protocolTool;
    private readonly IReadOnlySet<string> _acceptedKeys;
    private readonly IWritePreviewInvocation _invocation;
    private readonly Func<WriteToolError, CallToolResult> _reject;

    public WritePreviewArgumentsTool(
        McpServerTool inner,
        IWritePreviewInvocation invocation,
        Func<WriteToolError, CallToolResult> reject
    )
        : base(inner)
    {
        _protocolTool = AddReferenceSchema(inner.ProtocolTool);
        _acceptedKeys = _protocolTool
            .InputSchema.GetProperty("properties")
            .EnumerateObject()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        _invocation = invocation;
        _reject = reject;
    }

    public override Tool ProtocolTool => _protocolTool;

    public override ValueTask<CallToolResult> InvokeAsync(
        RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken = default
    )
    {
        var arguments = request.Params.Arguments;
        if (arguments is null)
            return base.InvokeAsync(request, cancellationToken);

        string? previewId = null;
        if (arguments.Keys.Contains(PreviewIdKey, StringComparer.Ordinal))
        {
            var detail = CheckReference(arguments, out previewId);
            if (detail is not null)
                return ValueTask.FromResult(
                    _reject(
                        new(
                            WorkerFailureCategories.ValidationError,
                            StrictArgumentsTool.Message(_protocolTool.Name, detail, _acceptedKeys)
                        )
                    )
                );
        }
        else if (
            !arguments.TryGetValue(DryRunKey, out var dryRun)
            || dryRun.ValueKind != JsonValueKind.True
        )
        {
            return base.InvokeAsync(request, cancellationToken);
        }

        var rawArguments =
            arguments as IReadOnlyDictionary<string, JsonElement>
            ?? new Dictionary<string, JsonElement>(arguments, StringComparer.Ordinal);
        return _invocation.InvokeAsync(
            _protocolTool.Name,
            rawArguments,
            previewId,
            InvokeWriteAsync,
            _reject,
            cancellationToken
        );

        async ValueTask<CallToolResult> InvokeWriteAsync(
            IDictionary<string, JsonElement> directArguments,
            CancellationToken token
        )
        {
            // The context still owns the original MCP request, services, metadata, and client for elicitation.
            var originalArguments = request.Params.Arguments;
            request.Params.Arguments = directArguments;
            try
            {
                return await base.InvokeAsync(request, token).ConfigureAwait(false);
            }
            finally
            {
                request.Params.Arguments = originalArguments;
            }
        }
    }

    private string? CheckReference(
        IDictionary<string, JsonElement> arguments,
        out string? previewId
    )
    {
        previewId = null;
        var unknown = arguments.Keys.FirstOrDefault(key => !_acceptedKeys.Contains(key));
        if (unknown is not null)
            return StrictArgumentsTool.UnknownArgument(unknown);

        if (arguments.Keys.Any(key => key is not PreviewIdKey and not DryRunKey))
            return "'previewId' cannot be combined with direct arguments";
        if (
            arguments.TryGetValue(DryRunKey, out var dryRun)
            && dryRun.ValueKind != JsonValueKind.False
        )
            return "with 'previewId', 'dryRun' must be omitted or false";

        var value = arguments[PreviewIdKey];
        if (
            value.ValueKind != JsonValueKind.String
            || value.GetString() is not { } id
            || !HasPreviewIdFormat(id)
        )
            return "'previewId' must be a write preview ID";

        previewId = id;
        return null;
    }

    private static bool HasPreviewIdFormat(string id)
    {
        if (
            id.Length != PreviewIdLength
            || !id.StartsWith(PreviewIdPrefix, StringComparison.Ordinal)
        )
            return false;

        foreach (var character in id.AsSpan(PreviewIdPrefix.Length))
            if (!char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_')
                return false;

        return true;
    }

    /// <summary>
    /// Adds <c>previewId</c> to a flat object schema. The two call forms are stated in the
    /// description and enforced by <see cref="CheckReference"/> and the strict direct binding:
    /// a top-level oneOf/anyOf/allOf makes Claude Code drop the tool (issue #288).
    /// </summary>
    private static Tool AddReferenceSchema(Tool tool)
    {
        var document = JsonSerializer.SerializeToNode(tool, McpJsonUtilities.DefaultOptions)!;
        var schema = document["inputSchema"]!.AsObject();
        var directRequired = schema["required"]
            ?.AsArray()
            .Select(name => $"'{name!.GetValue<string>()}'")
            .ToArray();
        schema.Remove("required");

        var directForm = directRequired is { Length: > 0 }
            ? $"Without it, the direct arguments apply and {string.Join(", ", directRequired)} {(directRequired.Length == 1 ? "is" : "are")} required."
            : "Without it, the direct arguments apply.";
        schema["properties"]![PreviewIdKey] = new JsonObject
        {
            ["type"] = "string",
            ["description"] =
                "Apply using the ID from a preview of this same write tool. Send it alone, with 'dryRun' omitted or false. "
                + directForm
                + " Unavailable or consumed IDs return validation_error; run a fresh preview.",
            ["pattern"] = "^wp1_[A-Za-z0-9_-]{43}$",
            ["minLength"] = PreviewIdLength,
            ["maxLength"] = PreviewIdLength,
        };
        return document.Deserialize<Tool>(McpJsonUtilities.DefaultOptions)!;
    }
}
