namespace TiaMcpServer.Contracts.Block;

/// <summary>
/// The create_block block-type/language rule. Host request validation, the dry-run plan and the
/// worker all call it, so preview and apply accept and refuse the same pairs.
/// </summary>
public static class BlockCreateRules
{
    /// <summary>The upper-cased block type and the upper-cased language, defaulted when omitted.</summary>
    public static (string BlockType, string Language) Normalize(string blockType, string? language)
    {
        var normalizedType = blockType.ToUpperInvariant();
        var normalizedLanguage = language ?? (IsDataBlock(normalizedType) ? "DB" : "LAD");
        return (normalizedType, normalizedLanguage.ToUpperInvariant());
    }

    /// <summary>Null when the normalized pair is supported, otherwise the refusal message.</summary>
    public static string? Validate(string normalizedBlockType, string normalizedLanguage)
    {
        if (IsDataBlock(normalizedBlockType))
        {
            return normalizedLanguage == "DB"
                ? null
                : $"Block type '{normalizedBlockType}' uses language 'DB'; '{normalizedLanguage}' is not supported. "
                    + "Omit the language parameter for data blocks.";
        }

        if (normalizedBlockType is not ("FB" or "FC" or "OB"))
        {
            return $"Unsupported block type '{normalizedBlockType}'.";
        }

        if (normalizedLanguage is not ("LAD" or "FBD" or "STL" or "SCL" or "GRAPH"))
        {
            return $"Unsupported programming language '{normalizedLanguage}'.";
        }

        return normalizedLanguage == "GRAPH" && normalizedBlockType != "FB"
            ? "GRAPH is supported only for function blocks (FB)."
            : null;
    }

    private static bool IsDataBlock(string normalizedBlockType) =>
        normalizedBlockType is "GLOBALDB" or "DB";
}
