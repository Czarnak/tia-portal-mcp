namespace TiaMcpServer.Contracts.Block;

/// <summary>
/// The fixed refusal texts of <see cref="BlockBundleText"/>. They carry no submitted content or
/// project data, so an import failure may report them verbatim instead of a generic summary.
/// </summary>
public static class BlockBundleFormatMessages
{
    public const string EmptyBundle = "A block bundle must contain at least one document.";
    public const string DelimiterInContent =
        "Block bundle content must not contain a line that parses as a document delimiter.";
    public const string ContentRequired = "Block import document content is required.";
    public const string UndeclaredContent =
        "Block import bundle contains undeclared content: text before the first "
        + "'--- FILE: <name> ---' line. Remove it, or submit a single document without delimiters.";
    public const string EmptyDocument = "Every declared block import document must have content.";
    public const string DuplicateDocumentName = "Block import document names must be unique.";
    public const string InvalidDelimiter = "Block import bundle delimiter is invalid.";
    public const string InvalidDocumentName = "Block import document name is invalid.";

    private static readonly string[] All =
    {
        EmptyBundle,
        DelimiterInContent,
        ContentRequired,
        UndeclaredContent,
        EmptyDocument,
        DuplicateDocumentName,
        InvalidDelimiter,
        InvalidDocumentName,
    };

    public static bool IsFormatRefusal(string? message) =>
        message is not null && Array.IndexOf(All, message) >= 0;
}
